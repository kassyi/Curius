#nullable enable
using System.Reflection;
using Xunit.Abstractions;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Expressions;

// The stack that a level of the recursive evaluation (EvaluateOnCallStack) takes, for every kind of vector node:
// - the method that computes a node is never inlined into the recursive one, whose frame stays on the stack for every
//   level below it;
// - after the runtime has recompiled the recursion with a profile, 64 levels still evaluate on a 256 KB stack. The
//   frames before that can be smaller, so a check without the warm-up passes while a long-running process overflows.

/// <summary>The stack that a level of the recursive evaluation of vector expressions takes.</summary>
[Category(TestCategory.Stdlib)]
public sealed class VectorRecursionStackTests(ITestOutputHelper output)
{
    private const int SmallStack = 256 * 1024;
    private const int MaxDepth = VectorExpressionRecursion.MaxCallStackDepth;

    // What is left of the small stack below the levels is for the launch of the deepest node: half of it in a Release
    // build, an eighth in a Debug build, whose frames are not optimized (and where nothing is inlined)
#if DEBUG
    private const int MaxBytesPerLevel = SmallStack * 7 / 8 / MaxDepth;
#else
    private const int MaxBytesPerLevel = SmallStack / 2 / MaxDepth;
#endif

    // Enough evaluations and pauses for the runtime to instrument the recursion and to recompile it with the profile
    private const int WarmUpRounds = 5;
    private const int EvaluationsPerRound = 4;
    private static readonly TimeSpan s_recompilationPause = TimeSpan.FromMilliseconds(250);

    /// <summary>Gets the kinds of nodes, one chain each.</summary>
    public static TheoryData<string> Kinds => new(Chains.Names);

    // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Expressions/VectorNotExpression.cs Apply -> without its
    // NoInlining
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void Apply_OfEveryVectorNode_IsNeverInlined()
    {
        var nodes = typeof(IVectorOperator).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && type.IsAssignableTo(typeof(IVectorOperator)))
            .ToList();

        // A node without a public Apply (an explicit implementation) is reported as well
        Type[] parameters = [typeof(GpuWorkspace), typeof(VectorRequest).MakeByRefType(), typeof(VectorResult),
            typeof(VectorResult)];
        var inlinable = nodes
            .Where(type => type.GetMethod(nameof(IVectorOperator.Apply), parameters)
                ?.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining) != true)
            .Select(type => type.Name);

        Assert.NotEmpty(nodes);
        Assert.Empty(inlinable);
    }

    // mutant: every Apply without its NoInlining, in a Release build (the Debug build neither inlines nor recompiles)
    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Kinds))]
    public void EvaluateOnCallStack_AfterTheRecursionIsRecompiled_FitsTheSmallStack(string kind)
    {
        var bytesPerLevel = 0L;
        LimitedStack.Run(4 << 20, cpuFallback: false, workspace =>
        {
            using var inputs = new Inputs(workspace);
            for (var round = 0; round < WarmUpRounds; round++)
            {
                for (var i = 0; i < EvaluationsPerRound; i++)
                {
                    Chains.Evaluate(kind, inputs, MaxDepth);
                }

                Thread.Sleep(s_recompilationPause);
            }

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
            if (s_ints.TryGetValue(kind, out var ints))
            {
                return EvaluateInts(ints.Step, inputs, (levels - ints.LevelsBelow) / ints.Levels);
            }

            return s_floats.TryGetValue(kind, out var floats)
                ? EvaluateFloats(floats.Step, inputs, (levels - floats.LevelsBelow) / floats.Levels)
                : EvaluateFlags(s_flags[kind], inputs, levels);
        }

        private static long EvaluateInts(
            Func<Inputs, IGpuBigIntVectorExpression, IGpuBigIntVectorExpression> step, Inputs inputs, int steps)
        {
            var leaf = new IntLeaf(inputs.Ints);
            IGpuBigIntVectorExpression chain = leaf;
            for (var k = 0; k < steps; k++)
            {
                chain = step(inputs, chain);
            }

            using (chain)
            {
                Assert.Equal(Inputs.Elements, chain.EvaluateOnCallStack(inputs.Workspace).Length);
            }

            return leaf.StackAddress;
        }

        private static long EvaluateFloats(
            Func<Inputs, IGpuBigFloatVectorExpression, IGpuBigFloatVectorExpression> step, Inputs inputs, int steps)
        {
            var leaf = new FloatLeaf(inputs.Floats);
            IGpuBigFloatVectorExpression chain = leaf;
            for (var k = 0; k < steps; k++)
            {
                chain = step(inputs, chain);
            }

            using (chain)
            {
                Assert.Equal(Inputs.Elements, chain.EvaluateOnCallStack(inputs.Workspace).Length);
            }

            return leaf.StackAddress;
        }

        private static long EvaluateFlags(
            Func<Inputs, IGpuBoolVectorExpression, IGpuBoolVectorExpression> step, Inputs inputs, int levels)
        {
            // The comparison over the leaf is the first level
            var leaf = new IntLeaf(inputs.Ints);
            var chain = leaf.IsNotEqualTo(inputs.Zero);
            for (var k = 1; k < levels; k++)
            {
                chain = step(inputs, chain);
            }

            using (chain)
            {
                Assert.Equal(Inputs.Elements, chain.EvaluateOnCallStack(inputs.Workspace).Length);
            }

            return leaf.StackAddress;
        }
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

    // A leaf that records the address of a local of its evaluation
    private sealed class IntLeaf(IGpuBigIntVectorExpression inner) : IGpuBigIntVectorExpression
    {
        public long StackAddress { get; private set; }

        public int Length => inner.Length;

        public int WordsPerElement => inner.WordsPerElement;

        public unsafe GpuBigIntArrayView Evaluate(GpuWorkspace workspace, int elementOffset = 0,
            int? elementCount = null, GpuBigUIntArrayView targetResult = default)
        {
            byte here = 0;
            StackAddress = (long)&here;
            return inner.Evaluate(workspace, elementOffset, elementCount, targetResult);
        }

        public void Dispose() => inner.Dispose();
    }

    // The same for a floating-point vector
    private sealed class FloatLeaf(IGpuBigFloatVectorExpression inner) : IGpuBigFloatVectorExpression
    {
        public long StackAddress { get; private set; }

        public int Length => inner.Length;

        public int WordsPerElement => inner.WordsPerElement;

        public unsafe GpuBigFloatArrayView Evaluate(GpuWorkspace workspace, int elementOffset = 0,
            int? elementCount = null, GpuBigFloatArrayView targetResult = default)
        {
            byte here = 0;
            StackAddress = (long)&here;
            return inner.Evaluate(workspace, elementOffset, elementCount, targetResult);
        }

        public void Dispose() => inner.Dispose();
    }
}
