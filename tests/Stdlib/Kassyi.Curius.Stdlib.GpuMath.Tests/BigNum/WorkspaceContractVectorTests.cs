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
    private sealed record Row(string Name, Action<GpuWorkspace, GpuWorkspace, bool> Run);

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
        var failure = Record.Exception(() => row.Run(home, other, false));
        var rejected = failure is ArgumentException argument && argument.Message.Contains("GpuWorkspace");
        Assert.False(rejected, failure?.Message);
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
