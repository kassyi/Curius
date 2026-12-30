#nullable enable

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1): the vector expressions and the matrix require every operand
// (array, scalar, matrix) to share the workspace that evaluates them. The walk runs before any element is evaluated.
// - P-reject: one operand on workspace B, the evaluation on workspace A, throws ArgumentException that says the operands
//   must share a workspace. Run on the GPU and under the CPU fallback.
// - P-share: the same expression with every operand on A is not rejected for its workspaces.
// The float scalar is the case of GpuFloatOperand.From, which used to drop the workspace of the number.
//
// mutant: VectorWalk.cs `VectorWorkspaceChecks.ThrowIfOther(root, workspace)` -> removed (red: the vector rows whose
//   operand check sits only in the walk)
// mutant: GpuFloatOperand.From `Workspace = number.Workspace` -> removed (red: the float scalar rows)
// mutant: WorkspaceChecks.cs `Differs` inverted (red: every row, both kinds)
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class WorkspaceContractVectorTests
{
    private const int Words = 4;
    private const int Length = 3;

    // Whether the scalar or the second array is the operand on the other workspace
    // Refusal: what the call throws on one workspace too, for a reason of its own
    private sealed record Row(string Name, Action<GpuWorkspace, GpuWorkspace, bool> Run, Type? Refusal = null);

    private static readonly Row[] s_rows =
    [
        new("Int.SelectAdd.Scalar", (home, other, mixed) =>
        {
            using var array = IntArray(home);
            using var scalar = new GpuBigInt(GpuBigUInt.FromBigInteger(mixed ? other : home, 5, Words), false);
            using var expression = array.AsVectorizedEnumerable().SelectAdd(scalar);
            _ = expression.Evaluate(home);
        }),
        new("Int.SelectMultiply.Scalar", (home, other, mixed) =>
        {
            using var array = IntArray(home);
            using var scalar = new GpuBigInt(GpuBigUInt.FromBigInteger(mixed ? other : home, 5, Words), false);
            using var expression = array.AsVectorizedEnumerable().SelectMultiply(scalar);
            _ = expression.Evaluate(home);
        }),
        new("Int.IsEqualTo.Scalar", (home, other, mixed) =>
        {
            using var array = IntArray(home);
            using var scalar = new GpuBigInt(GpuBigUInt.FromBigInteger(mixed ? other : home, 5, Words), false);
            using var expression = array.AsVectorizedEnumerable().IsEqualTo(scalar);
            _ = expression.Evaluate(home);
        }),
        new("Int.ZipAdd.Array", (home, other, mixed) =>
        {
            using var left = IntArray(home);
            using var right = IntArray(mixed ? other : home);
            using var expression = left.AsVectorizedEnumerable().ZipAdd(right.AsVectorizedEnumerable());
            _ = expression.Evaluate(home);
        }),
        new("Int.Chain.DeepLeaf", (home, other, mixed) =>
        {
            // The mismatched leaf sits under three nodes, so the walk has to descend
            using var left = IntArray(home);
            using var right = IntArray(mixed ? other : home);
            using var expression = left.AsVectorizedEnumerable().ZipAdd(right.AsVectorizedEnumerable())
                .SelectAdd(new GpuBigInt(GpuBigUInt.FromBigInteger(home, 1, Words), false)).Take(2);
            _ = expression.Evaluate(home);
        }),
        new("Float.SelectAdd.Scalar", (home, other, mixed) =>
        {
            using var array = FloatArray(home);
            using var scalar = Float(mixed ? other : home);
            using var expression = array.AsVectorizedEnumerable().SelectAdd(scalar);
            _ = expression.Evaluate(home);
        }),
        new("Float.SelectMultiply.Scalar", (home, other, mixed) =>
        {
            using var array = FloatArray(home);
            using var scalar = Float(mixed ? other : home);
            using var expression = array.AsVectorizedEnumerable().SelectMultiply(scalar);
            _ = expression.Evaluate(home);
        }),
        new("Float.SelectPow.Scalar", (home, other, mixed) =>
        {
            using var array = FloatArray(home);
            using var scalar = Float(mixed ? other : home);
            using var expression = array.AsVectorizedEnumerable().SelectPow(scalar);
            _ = expression.Evaluate(home);
        }),
        new("Float.IsEqualTo.Scalar", (home, other, mixed) =>
        {
            using var array = FloatArray(home);
            using var scalar = Float(mixed ? other : home);
            using var expression = array.AsVectorizedEnumerable().IsEqualTo(scalar);
            _ = expression.Evaluate(home);
        }),
        new("Float.ZipAdd.Array", (home, other, mixed) =>
        {
            using var left = FloatArray(home);
            using var right = FloatArray(mixed ? other : home);
            using var expression = left.AsVectorizedEnumerable().ZipAdd(right.AsVectorizedEnumerable());
            _ = expression.Evaluate(home);
        }),
        // The length of an array is known on the host, so this count evaluates no vector node
        new("Int.Count.Array", (home, other, mixed) =>
        {
            using var array = IntArray(mixed ? other : home);
            using var result = array.AsVectorizedEnumerable().Count().Evaluate(home);
        }),
        new("Float.CountOnWorkspace.Array", (home, other, mixed) =>
        {
            using var array = FloatArray(mixed ? other : home);
            Assert.Equal(Length, array.AsVectorizedEnumerable().Count(home));
        }),
        new("Float.Count.ZipAdd.Array", (home, other, mixed) =>
        {
            using var left = FloatArray(home);
            using var right = FloatArray(mixed ? other : home);
            Assert.Equal(Length, left.AsVectorizedEnumerable().ZipAdd(right.AsVectorizedEnumerable()).Count());
        }),
        // A vector with no elements launches nothing for its reductions
        new("Int.Sum.Empty", (home, other, mixed) =>
        {
            using var array = IntArray(mixed ? other : home);
            using var result = array.AsVectorizedEnumerable().Take(0).Sum().Evaluate(home);
        }),
        new("Int.Sum.Empty.Target", (home, other, mixed) =>
        {
            using var array = IntArray(home);
            var sum = array.AsVectorizedEnumerable().Take(0).Sum().Node;
            using var target = new GpuBigUInt(mixed ? other : home, sum.NumWords);
            _ = sum.Evaluate(home, target);
        }),
        new("Int.Any.Empty", (home, other, mixed) =>
        {
            using var array = IntArray(mixed ? other : home);
            using var scalar = new GpuBigInt(GpuBigUInt.FromBigInteger(home, 5, Words), false);
            Assert.False(array.AsVectorizedEnumerable().Take(0).IsEqualTo(scalar).Any().Evaluate(home));
        }),
        new("Float.Sum.Empty", (home, other, mixed) =>
        {
            using var array = FloatArray(mixed ? other : home);
            using var result = array.AsVectorizedEnumerable().Take(0).Sum(home);
        }),
        // The target of the caller on another workspace, for the roots that do not build a VectorScalarOperands
        new("Int.SelectSqrt.Target", (home, other, mixed) => IntRootTarget(home, other, mixed, a => a.SelectSqrt())),
        new("Int.SelectDivideByUInt32.Target",
            (home, other, mixed) => IntRootTarget(home, other, mixed, a => a.SelectDivideByUInt32(3))),
        new("Int.Take.Target", (home, other, mixed) => IntRootTarget(home, other, mixed, a => a.Take(2))),
        new("Int.Skip.Target", (home, other, mixed) => IntRootTarget(home, other, mixed, a => a.Skip(1))),
        new("Int.Where.Target", (home, other, mixed) => IntRootTarget(home, other, mixed,
            a => a.Where(a.IsEqualTo(new GpuBigInt(GpuBigUInt.FromBigInteger(home, 5, Words), false)))),
            Refusal: typeof(NotSupportedException)), // the size of a Where is known only on the device
        new("Int.SelectSqrt.EvaluateOnCallStack.Target", (home, other, mixed) =>
        {
            using var array = IntArray(home);
            using var expression = array.AsVectorizedEnumerable().SelectSqrt();
            using var target = new GpuBigUIntArray(mixed ? other : home, Length, expression.WordsPerElement);
            _ = expression.EvaluateOnCallStack(home, targetResult: target);
        }),
        new("Float.SelectSqrt.EvaluateTo.Destination",
            (home, other, mixed) => FloatRootTo(home, other, mixed, a => a.SelectSqrt())),
        new("Float.SelectRsqrt.EvaluateTo.Destination",
            (home, other, mixed) => FloatRootTo(home, other, mixed, a => a.SelectRsqrt())),
        new("Float.SelectReciprocal.EvaluateTo.Destination",
            (home, other, mixed) => FloatRootTo(home, other, mixed, a => a.SelectReciprocal())),
        new("Float.SelectExp.EvaluateTo.Destination",
            (home, other, mixed) => FloatRootTo(home, other, mixed, a => a.SelectExp())),
        new("Float.SelectLog.EvaluateTo.Destination",
            (home, other, mixed) => FloatRootTo(home, other, mixed, a => a.SelectLog())),
        new("Float.SelectDivideByUInt32.EvaluateTo.Destination",
            (home, other, mixed) => FloatRootTo(home, other, mixed, a => a.SelectDivideByUInt32(3))),
        new("Float.Take.EvaluateTo.Destination",
            (home, other, mixed) => FloatRootTo(home, other, mixed, a => a.Take(2))),
        new("Float.SelectSqrt.Evaluate.Target", (home, other, mixed) =>
        {
            using var array = FloatArray(home);
            using var expression = array.AsVectorizedEnumerable().SelectSqrt();
            using var target = new GpuBigFloatArray(mixed ? other : home, Length, expression.WordsPerElement);
            _ = expression.Evaluate(home, targetResult: target);
        }),
        new("Float.SelectSqrt.EvaluateOnCallStack.Target", (home, other, mixed) =>
        {
            using var array = FloatArray(home);
            using var expression = array.AsVectorizedEnumerable().SelectSqrt();
            using var target = new GpuBigFloatArray(mixed ? other : home, Length, expression.WordsPerElement);
            _ = expression.EvaluateOnCallStack(home, targetResult: target);
        }),
        new("Matrix.Multiply", (home, other, mixed) =>
        {
            using var v = new GpuBigIntMatrix2x2(home, Words, false);
            using var u = new GpuBigIntMatrix2x2(mixed ? other : home, Words, false);
            GpuBigIntMatrix2x2.Multiply(v, u).Dispose();
        })
    ];

    public static TheoryData<string> Names
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var row in s_rows)
            {
                data.Add(row.Name);
            }

            return data;
        }
    }

    // Vector expressions are not supported under the CPU fallback (DeviceCounted.ThrowIfCpuFallback throws
    // NotSupportedException first), so only the matrix row runs there
    public static TheoryData<string> CpuNames => ["Matrix.Multiply"];

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(Names))]
    public void Operand_OnAnotherWorkspace_ThrowsArgumentException(string name)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        AssertRejected(name);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [MemberData(nameof(CpuNames))]
    public void OperandUnderCpuFallback_OnAnotherWorkspace_ThrowsArgumentException(string name)
    {
        using var scope = CpuFallbackScope.Enter();
        AssertRejected(name);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(Names))]
    public void Operands_OnOneWorkspace_AreNotRejectedForTheirWorkspaces(string name)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        AssertNotRejected(name);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [MemberData(nameof(CpuNames))]
    public void OperandsUnderCpuFallback_OnOneWorkspace_AreNotRejectedForTheirWorkspaces(string name)
    {
        using var scope = CpuFallbackScope.Enter();
        AssertNotRejected(name);
    }

    private static void AssertRejected(string name)
    {
        var row = Find(name);
        using var home = new GpuWorkspace(4096);
        using var other = new GpuWorkspace(4096);
        var failure = Assert.Throws<ArgumentException>(() => row.Run(home, other, true));
        Assert.Contains("GpuWorkspace", failure.Message);
    }

    private static void AssertNotRejected(string name)
    {
        var row = Find(name);
        using var home = new GpuWorkspace(4096);
        using var other = new GpuWorkspace(4096);
        Assert.Equal(row.Refusal, Record.Exception(() => row.Run(home, other, false))?.GetType());
    }

    private static Row Find(string name)
    {
        foreach (var row in s_rows)
        {
            if (row.Name == name)
            {
                return row;
            }
        }

        throw new ArgumentException("No such row: " + name, nameof(name));
    }

    private static void IntRootTarget(GpuWorkspace home, GpuWorkspace other, bool mixed,
        Func<IGpuBigIntVectorExpression, IGpuBigIntVectorExpression> build)
    {
        using var array = IntArray(home);
        using var expression = build(array.AsVectorizedEnumerable());
        using var target = new GpuBigUIntArray(mixed ? other : home, Length, expression.WordsPerElement);
        _ = expression.Evaluate(home, targetResult: target);
    }

    private static void FloatRootTo(GpuWorkspace home, GpuWorkspace other, bool mixed,
        Func<IGpuBigFloatVectorExpression, IGpuBigFloatVectorExpression> build)
    {
        using var array = FloatArray(home);
        using var expression = build(array.AsVectorizedEnumerable());
        using var destination = new GpuBigFloatArray(mixed ? other : home, Length, expression.WordsPerElement);
        expression.EvaluateTo(home, destination);
    }

    private static GpuBigIntArray IntArray(GpuWorkspace workspace)
    {
        // The values are not read here: only the workspace of the array matters
        return new GpuBigIntArray(workspace, Length, Words);
    }

    private static GpuBigFloatArray FloatArray(GpuWorkspace workspace)
    {
        var array = new GpuBigFloatArray(workspace, Length, Words);
        for (var i = 0; i < Length; i++)
        {
            using var element = Float(workspace);
            array.SetElement(i, element);
        }

        return array;
    }

    private static GpuBigFloat Float(GpuWorkspace workspace) =>
        new(GpuBigUInt.FromBigInteger(workspace, 7, Words), 0, false);
}
