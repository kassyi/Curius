#nullable enable
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit.Abstractions;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Expressions;

// The stack that a level of the recursive evaluation (EvaluateOnCallStack) takes, for every kind of vector node:
// - the methods that check a request and compute a node are never inlined into the recursive one, whose frame stays on
//   the stack for every level below it;
// - after the runtime has recompiled the recursion with a profile, 64 levels still evaluate on a 256 KB stack;
// - the chains measured contain every type of node.
// The first property is the one that decides: which frame the runtime compiles depends on what ran before, so the
// measurement confirms it for one history (every kind, with and without a caller's target) and cannot replace it.

/// <summary>The stack that a level of the recursive evaluation of vector expressions takes.</summary>
[Category(TestCategory.Stdlib)]
public sealed class VectorRecursionStackTests(ITestOutputHelper output)
{
    private const int SmallStack = 256 * 1024;
    private const int LargeStack = 4 << 20;
    private const int MaxDepth = VectorExpressionRecursion.MaxCallStackDepth;

    // What is left of the small stack below the levels is for the launch of the deepest node: half of it in a Release
    // build, an eighth in a Debug build, whose frames are not optimized (and where nothing is inlined)
#if DEBUG
    private const int MaxBytesPerLevel = SmallStack * 7 / 8 / MaxDepth;
#else
    private const int MaxBytesPerLevel = SmallStack / 2 / MaxDepth;
#endif

    // Enough evaluations and pauses for the runtime to instrument the recursion and to recompile it with the profile
    private const int WarmUpRounds = 10;
    private const int TargetsPerRound = 20;
    private static readonly TimeSpan s_recompilationPause = TimeSpan.FromMilliseconds(250);

    // Once for all kinds
    private static readonly Lazy<int> s_warmUp = new(WarmUp);

    /// <summary>Gets the kinds of nodes, one chain each.</summary>
    public static TheoryData<string> Kinds => new(Chains.Names);

    // Reflection, because NoInlining is an instruction to the runtime: only the metadata that the runtime reads shows
    // whether it is there.
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Expressions/VectorNotExpression.cs Apply -> without its
    //         NoInlining
    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Expressions/VectorUnaryExpressions.cs Enter -> without its
    //         NoInlining
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void ApplyAndEnter_OfEveryVectorNode_AreNeverInlined()
    {
        var request = typeof(VectorRequest).MakeByRefType();
        Type[] applyParameters = [typeof(GpuWorkspace), request, typeof(VectorResult), typeof(VectorResult)];
        var inlinable = NodeTypes()
            .SelectMany(type => new[]
            {
                (Type: type, Name: nameof(IVectorOperator.Apply), Parameters: applyParameters),
                (Type: type, Name: nameof(IVectorOperator.Enter), Parameters: [request])
            })
            .Where(method => IsInlinable(method.Type, method.Name, method.Parameters))
            .Select(method => $"{method.Type.Name}.{method.Name}");

        Assert.NotEmpty(NodeTypes());
        Assert.Empty(inlinable);
    }

    // mutant: the chain "IntSkip" removed from the kinds
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void Kinds_OfTheChains_ContainEveryVectorNode()
    {
        var measured = new HashSet<Type>();
        LimitedStack.Run(LargeStack, cpuFallback: false, workspace =>
        {
            using var inputs = new Inputs(workspace);
            foreach (var kind in Chains.Names)
            {
                using var chain = Chains.Build(kind, inputs, 2);
                measured.UnionWith(chain.Nodes()
                    .Select(node => ImplementingType(node.GetType(), nameof(IVectorOperator.Apply))));
            }
        });

        Assert.Empty(NodeTypes()
            .Select(type => ImplementingType(type, nameof(IVectorOperator.Apply)))
            .Except(measured)
            .Select(type => type.Name));
    }

    // mutant: every Apply and Enter without its NoInlining, in a Release build (the Debug build neither inlines nor
    //         recompiles)
    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Kinds))]
    public void EvaluateOnCallStack_AfterTheRecursionIsRecompiled_FitsTheSmallStack(string kind)
    {
        Assert.Equal(WarmUpRounds, s_warmUp.Value);

        var bytesPerLevel = 0L;
        LimitedStack.Run(LargeStack, cpuFallback: false, workspace =>
        {
            using var inputs = new Inputs(workspace);

            // What lies below the last level and above the first one is the same at both depths
            var deep = Chains.Evaluate(kind, inputs, MaxDepth);
            var shallow = Chains.Evaluate(kind, inputs, MaxDepth / 2);
            bytesPerLevel = (shallow - deep) / (MaxDepth - MaxDepth / 2);
        });

        output.WriteLine($"{kind}: {bytesPerLevel} bytes of stack per level");
        Assert.InRange(bytesPerLevel, 1, MaxBytesPerLevel);

        // Only after the check above: an overflow ends the process
        LimitedStack.Run(SmallStack, cpuFallback: false, workspace =>
        {
            using var inputs = new Inputs(workspace);
            Assert.NotEqual(0, Chains.Evaluate(kind, inputs, MaxDepth));
        });
    }

    // Evaluates every kind, and single nodes into a caller's target, whose checks the profile then finds hot
    private static int WarmUp()
    {
        var rounds = 0;
        LimitedStack.Run(LargeStack, cpuFallback: false, workspace =>
        {
            using var inputs = new Inputs(workspace);
            for (; rounds < WarmUpRounds; rounds++)
            {
                for (var i = 0; i < TargetsPerRound; i++)
                {
                    EvaluateIntoTargets(inputs);
                }

                foreach (var kind in Chains.Names)
                {
                    Chains.Evaluate(kind, inputs, MaxDepth);
                }

                Thread.Sleep(s_recompilationPause);
            }
        });
        return rounds;
    }

    private static void EvaluateIntoTargets(Inputs inputs)
    {
        IGpuBigIntVectorExpression[] ints = [inputs.Ints.SelectAdd(inputs.Zero), inputs.Ints.ZipSubtract(inputs.Ints),
            new VectorSqrtExpression(inputs.Ints)];
        foreach (var node in ints)
        {
            using (node)
            {
                using var target = new GpuBigIntArray(inputs.Workspace, Inputs.Elements, node.WordsPerElement);
                node.EvaluateOnCallStack(inputs.Workspace, 0, Inputs.Elements, target.Values);
            }
        }

        IGpuBigFloatVectorExpression[] floats = [inputs.Floats.SelectAdd(inputs.FloatZero),
            inputs.Floats.ZipSubtract(inputs.Floats),
            new FloatVectorUnaryExpression(inputs.Floats, FloatVectorUnaryOpKind.Sqrt)];
        foreach (var node in floats)
        {
            using (node)
            {
                using var target = new GpuBigFloatArray(inputs.Workspace, Inputs.Elements, node.WordsPerElement);
                node.EvaluateOnCallStack(inputs.Workspace, 0, Inputs.Elements, target);
            }
        }
    }

    private static List<Type> NodeTypes() =>
    [
        .. typeof(IVectorOperator).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && type.IsAssignableTo(typeof(IVectorOperator)))
    ];

    // A method that is not public (an explicit implementation) is reported as well, unless the node takes the empty
    // default of the interface
    private static bool IsInlinable(Type type, string name, Type[] parameters) =>
        type.GetMethod(name, parameters) is { } method
            ? !method.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining)
            : ImplementingType(type, name) != typeof(IVectorOperator);

    // The type whose method runs: a base class for the nodes that differ in their operation only, or the interface
    private static Type ImplementingType(Type type, string name)
    {
        var map = type.GetInterfaceMap(typeof(IVectorOperator));
        var method = map.TargetMethods[Array.FindIndex(map.InterfaceMethods, method => method.Name == name)];
        return method.DeclaringType ?? throw new InvalidOperationException($"{method} has no declaring type.");
    }

    // Chains of one kind of node over a leaf that records where the stack is when it is evaluated. Every comparison is
    // true for every element, so each vector keeps its four elements.
    private static class Chains
    {
        // A step of two levels is a comparison and the Where that reads it. The chain of a Where over its source ends
        // one level early: the comparison that its last Where reads is the last level.
        private static readonly Dictionary<string, (int Levels, int LevelsBelow,
            Func<Inputs, IGpuBigIntVectorExpression, IGpuBigIntVectorExpression> Step)> s_ints = new()
        {
            ["IntScalar"] = (1, 0, static (i, e) => e.SelectAdd(i.Zero)),
            ["IntZip"] = (1, 0, static (i, e) => i.Ints.ZipSubtract(e)),
            ["IntUnary"] = (1, 0, static (_, e) => new VectorSqrtExpression(e)),
            ["IntTake"] = (1, 0, static (_, e) => new VectorTakeExpression(e, Inputs.Elements)),
            ["IntSkip"] = (1, 0, static (_, e) => new VectorSkipExpression(e, 0)),
            ["IntWhere"] = (1, 1, static (i, e) => e.Where(i.Ints.IsNotEqualTo(i.Zero))),
            ["IntCompareScalar"] = (2, 0, static (i, e) => i.Ints.Where(e.IsNotEqualTo(i.Zero))),
            ["IntCompareVector"] = (2, 0, static (i, e) => i.Ints.Where(e.IsEqualTo(i.Ints)))
        };

        private static readonly Dictionary<string, (int Levels, int LevelsBelow,
            Func<Inputs, IGpuBigFloatVectorExpression, IGpuBigFloatVectorExpression> Step)> s_floats = new()
        {
            ["FloatScalar"] = (1, 0, static (i, e) => e.SelectAdd(i.FloatZero)),
            ["FloatZip"] = (1, 0, static (i, e) => i.Floats.ZipSubtract(e)),
            ["FloatUnary"] = (1, 0, static (_, e) => new FloatVectorUnaryExpression(e, FloatVectorUnaryOpKind.Sqrt)),
            ["FloatTake"] = (1, 0, static (_, e) => new FloatVectorTakeExpression(e, Inputs.Elements)),
            ["FloatSkip"] = (1, 0, static (_, e) => new FloatVectorSkipExpression(e, 0)),
            ["FloatWhere"] = (1, 1, static (i, e) => e.Where(i.Ints.IsNotEqualTo(i.Zero))),
            ["FloatCompareScalar"] = (2, 0, static (i, e) => i.Floats.Where(e.IsGreaterThan(i.FloatZero))),
            ["FloatCompareVector"] = (2, 0, static (i, e) => i.Floats.Where(e.IsEqualTo(i.Floats)))
        };

        private static readonly Dictionary<string, Func<Inputs, IGpuBoolVectorExpression, IGpuBoolVectorExpression>>
            s_flags = new()
            {
                ["FlagNot"] = static (_, e) => e.Not(),
                ["FlagLogical"] = static (i, e) => i.Ints.IsNotEqualTo(i.Zero).And(e)
            };

        public static string[] Names => [.. s_ints.Keys, .. s_floats.Keys, .. s_flags.Keys];

        // Evaluates a chain of so many levels on the call stack; returns the stack address at its leaf
        public static long Evaluate(string kind, Inputs inputs, int levels)
        {
            using var chain = Build(kind, inputs, levels);
            return chain.Evaluate(inputs.Workspace);
        }

        public static Chain Build(string kind, Inputs inputs, int levels)
        {
            var probe = new StackProbe();
            if (s_ints.TryGetValue(kind, out var ints))
            {
                return Build(ints.Step, inputs, new IntLeaf(inputs.Ints, probe), probe,
                    (levels - ints.LevelsBelow) / ints.Levels);
            }

            // The comparison over the leaf is the first level of a chain of flags
            return s_floats.TryGetValue(kind, out var floats)
                ? Build(floats.Step, inputs, new FloatLeaf(inputs.Floats, probe), probe,
                    (levels - floats.LevelsBelow) / floats.Levels)
                : Build(s_flags[kind], inputs, new IntLeaf(inputs.Ints, probe).IsNotEqualTo(inputs.Zero), probe,
                    levels - 1);
        }

        private static Chain Build<T>(Func<Inputs, T, T> step, Inputs inputs, T root, StackProbe probe, int steps)
            where T : class, IDisposable
        {
            for (var k = 0; k < steps; k++)
            {
                root = step(inputs, root);
            }

            return new Chain(root, probe);
        }
    }

    private sealed class Chain(IDisposable root, StackProbe probe) : IDisposable
    {
        // Returns the stack address at the leaf
        public long Evaluate(GpuWorkspace workspace)
        {
            var length = root switch
            {
                IGpuBigIntVectorExpression ints => ints.EvaluateOnCallStack(workspace).Length,
                IGpuBigFloatVectorExpression floats => floats.EvaluateOnCallStack(workspace).Length,
                IGpuBoolVectorExpression flags => flags.EvaluateOnCallStack(workspace).Length,
                _ => throw new InvalidOperationException($"{root.GetType()} is not a vector expression.")
            };
            Assert.Equal(Inputs.Elements, length);
            return probe.Address;
        }

        public IEnumerable<IVectorOperator> Nodes() => Nodes(root);

        private static IEnumerable<IVectorOperator> Nodes(object node) =>
            node is IVectorOperator op
                ? Enumerable.Range(0, op.OperandCount).SelectMany(index => Nodes(op.GetOperand(index))).Prepend(op)
                : [];

        public void Dispose() => root.Dispose();
    }

    // The arrays of ones and the zero scalars that the chains read
    private sealed class Inputs : IDisposable
    {
        public const int Elements = 4;

        private readonly GpuBigIntArray _ints;
        private readonly GpuBigFloatArray _floats;

        public Inputs(GpuWorkspace workspace)
        {
            Workspace = workspace;
            _ints = new GpuBigIntArray(workspace, Elements, 1);
            workspace.Provider.CopyHostToDevice(_ints.Values.DevicePointer, [1u, 1u, 1u, 1u], Elements);
            workspace.Provider.CopyHostToDevice(_ints.Signs.DevicePointer, new uint[Elements], Elements);
            _floats = new GpuBigFloatArray(workspace, Elements, 4);
            using var one = GpuBigFloatTestHelpers.CreateFloat(workspace, 1);
            for (var i = 0; i < Elements; i++)
            {
                _floats.SetElement(i, one);
            }

            Zero = new GpuBigInt(GpuBigUInt.FromBigInteger(workspace, 0, 1), false);
            FloatZero = GpuBigFloatTestHelpers.CreateFloat(workspace, 0);
        }

        public GpuWorkspace Workspace { get; }

        public IGpuBigIntVectorExpression Ints => _ints.AsVectorizedEnumerable();

        public IGpuBigFloatVectorExpression Floats => _floats.AsVectorizedEnumerable();

        public GpuBigInt Zero { get; }

        public GpuBigFloat FloatZero { get; }

        public void Dispose()
        {
            FloatZero.Dispose();
            Zero.Dispose();
            _floats.Dispose();
            _ints.Dispose();
        }
    }

    // Where the stack is when a leaf is evaluated
    private sealed class StackProbe
    {
        public long Address { get; private set; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public unsafe void Record()
        {
            byte here = 0;
            Address = (long)&here;
        }
    }

    private sealed class IntLeaf(IGpuBigIntVectorExpression inner, StackProbe probe) : IGpuBigIntVectorExpression
    {
        public int Length => inner.Length;

        public int WordsPerElement => inner.WordsPerElement;

        public GpuBigIntArrayView Evaluate(GpuWorkspace workspace, int elementOffset = 0, int? elementCount = null,
            GpuBigUIntArrayView targetResult = default)
        {
            probe.Record();
            return inner.Evaluate(workspace, elementOffset, elementCount, targetResult);
        }

        public void Dispose() => inner.Dispose();
    }

    private sealed class FloatLeaf(IGpuBigFloatVectorExpression inner, StackProbe probe) : IGpuBigFloatVectorExpression
    {
        public int Length => inner.Length;

        public int WordsPerElement => inner.WordsPerElement;

        public GpuBigFloatArrayView Evaluate(GpuWorkspace workspace, int elementOffset = 0, int? elementCount = null,
            GpuBigFloatArrayView targetResult = default)
        {
            probe.Record();
            return inner.Evaluate(workspace, elementOffset, elementCount, targetResult);
        }

        public void Dispose() => inner.Dispose();
    }
}
