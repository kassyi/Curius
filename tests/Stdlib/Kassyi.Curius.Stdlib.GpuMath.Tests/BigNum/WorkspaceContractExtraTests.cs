using System.Numerics;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1), beyond the table of WorkspaceContractTableTests:
// - P-nothing-written: a call rejected for its workspaces leaves the result buffer as it was (the check runs before any
//   work is queued).
// - P-prewalk: the pre-walk of a vector expression rejects a scalar or an array leaf of another workspace by itself,
//   without evaluating (a rejection that came only from the evaluation of the node would let the evaluation of the
//   children queue work first).
// - P-empty: an empty view has no workspace and matches any workspace.
// - P-param: ArgumentException.ParamName names a parameter of the call.
//
// mutant: VectorBinaryScalarExpressionBase / VectorCompareScalarExpression `ThrowIfScalarOnOtherWorkspace` body -> empty
//   (red: the pre-walk rows of the int scalar nodes)
// mutant: GpuBigIntMath.Add `WorkspaceChecks.ThrowIfDifferent` -> removed (red: the result-unchanged and ParamName tests)
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class WorkspaceContractExtraTests
{
    private const int Words = 4;

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Add_OperandOnAnotherWorkspace_LeavesTheResultUnchanged()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var home = new GpuWorkspace(4096);
        using var other = new GpuWorkspace(4096);
        using var left = GpuBigUInt.FromBigInteger(home, 100, Words);
        using var right = GpuBigUInt.FromBigInteger(other, 7, Words);
        using var result = GpuBigUInt.FromBigInteger(home, 12345, Words + 1);

        var failure = Assert.Throws<ArgumentException>(() => GpuBigIntMath.Add(left, right, result));

        Assert.Equal("rightOperand", failure.ParamName);
        Assert.Equal(new BigInteger(12345), result.ToBigInteger());
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Add_ResultOnAnotherWorkspace_NamesTheResultBuffer()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var home = new GpuWorkspace(4096);
        using var other = new GpuWorkspace(4096);
        using var left = GpuBigUInt.FromBigInteger(home, 100, Words);
        using var right = GpuBigUInt.FromBigInteger(home, 7, Words);
        using var result = GpuBigUInt.FromBigInteger(other, 12345, Words + 1);

        var failure = Assert.Throws<ArgumentException>(() => GpuBigIntMath.Add(left, right, result));

        Assert.Equal("resultBuffer", failure.ParamName);
        Assert.Contains("resultBuffer", failure.Message);
        Assert.Equal(new BigInteger(12345), result.ToBigInteger());
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ModPow_OperandOnAnotherWorkspace_LeavesTheResultUnchanged()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var home = new GpuWorkspace(4096);
        using var other = new GpuWorkspace(4096);
        using var baseValue = GpuBigUInt.FromBigInteger(other, 5, Words);
        using var exponent = GpuBigUInt.FromBigInteger(home, 3, 1);
        using var modulus = GpuBigUInt.FromBigInteger(home, 13, Words);
        using var result = GpuBigUInt.FromBigInteger(home, 99, Words);

        var failure = Assert.Throws<ArgumentException>(() => GpuBigIntDivRem.ModPow(baseValue, exponent, modulus, result));

        Assert.Contains("GpuWorkspace", failure.Message);
        Assert.False(string.IsNullOrEmpty(failure.ParamName));
        Assert.Contains(failure.ParamName, failure.Message);
        Assert.Equal(new BigInteger(99), result.ToBigInteger());
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Add_EmptyViewOperand_IsNotRejectedForItsWorkspace()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var home = new GpuWorkspace(4096);
        using var left = GpuBigUInt.FromBigInteger(home, 100, Words);
        using var result = GpuBigUInt.FromBigInteger(home, 0, Words + 1);

        // An empty view has no workspace (Workspace is null) and so matches home; what the call does with its width is not checked here
        var failure = Record.Exception(() => GpuBigIntMath.Add(left, default(GpuBigUIntView), result));

        var rejected = failure is ArgumentException argument && argument.Message.Contains("GpuWorkspace");
        Assert.False(rejected, failure?.Message);
    }

    // The int scalar is checked by the pre-walk, which names the parameter "expression"; without it the throw comes later,
    // from the operand struct of the node ("scalar"), after the children have queued their work. The target of the call
    // keeps its sentinel in both cases, so the parameter name is what tells the two apart.
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void IntScalarOnAnotherWorkspace_ThrowsFromThePreWalkAndWritesNothing(bool compare)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var home = new GpuWorkspace(4096);
        using var other = new GpuWorkspace(4096);
        using var left = new GpuBigIntArray(home, 3, Words);
        using var right = new GpuBigIntArray(home, 3, Words);
        using var scalar = new GpuBigInt(GpuBigUInt.FromBigInteger(other, 5, Words), false);
        using var target = new GpuBigUIntArray(home, 3, Words);
        var sentinel = new uint[target.TotalWords];
        Array.Fill(sentinel, 0xDEADBEEFu);
        home.Provider.CopyHostToDevice(target.DevicePointer, sentinel, sentinel.Length, home.Stream);

        // The scalar is applied after a zip, so that the children have work to queue
        var zipped = left.AsVectorizedEnumerable().ZipAdd(right.AsVectorizedEnumerable());
        var failure = compare
            ? Assert.Throws<ArgumentException>(() => zipped.IsEqualTo(scalar).Evaluate(home))
            : Assert.Throws<ArgumentException>(() => zipped.SelectAdd(scalar).Evaluate(home, targetResult: target));

        Assert.Equal("expression", failure.ParamName);
        var after = new uint[sentinel.Length];
        home.Provider.CopyDeviceToHost(after, target.DevicePointer, after.Length, home.Stream);
        Assert.Equal(sentinel, after);
    }

    // The reduction and the count hold a vector of their own, which the walk of the signed tree hands to the vector pre-walk;
    // a tree that stops at the reduction node would queue the work of the other operand first and fail later
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Sum")]
    [InlineData("Max")]
    [InlineData("Min")]
    [InlineData("Count")]
    public void SignedTree_ReductionOfAVectorOnAnotherWorkspace_ThrowsFromThePreWalkAndWritesNothing(string reduction)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var home = new GpuWorkspace(4096);
        using var other = new GpuWorkspace(4096);
        using var vector = new GpuBigIntArray(other, 3, Words);
        using var homeNumber = GpuBigUInt.FromBigInteger(home, 5, Words);
        using var destination = GpuBigUInt.FromBigInteger(home, 12345, Words + 2);
        var leaf = new GpuBigInt(homeNumber, false);
        var source = vector.AsVectorizedEnumerable();

        using var tree = leaf + reduction switch
        {
            "Sum" => source.Sum(),
            "Max" => source.Max(),
            "Min" => source.Min(),
            _ => source.Count()
        };
        var failure = Assert.Throws<ArgumentException>(() => tree.Evaluate(destination));

        Assert.Equal("array", failure.ParamName);
        Assert.Contains("GpuWorkspace", failure.Message);
        Assert.Equal(new BigInteger(12345), destination.ToBigInteger());
    }

    public static TheoryData<string> PreWalkRows =>
    [
        "Int.SelectAdd.Scalar",
        "Int.IsEqualTo.Scalar",
        "Int.ScalarTree",
        "Float.SelectAdd.Scalar",
        "Float.IsEqualTo.Scalar",
        "Int.ArrayLeaf",
        "Float.ArrayLeaf"
    ];

    // The pre-walk alone, without evaluating the expression
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(PreWalkRows))]
    public void PreWalk_OperandOnAnotherWorkspace_ThrowsWithoutEvaluating(string name)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var home = new GpuWorkspace(4096);
        using var other = new GpuWorkspace(4096);
        using var intArray = new GpuBigIntArray(home, 3, Words);
        using var floatArray = new GpuBigFloatArray(home, 3, Words);
        using var otherIntArray = new GpuBigIntArray(other, 3, Words);
        using var otherFloatArray = new GpuBigFloatArray(other, 3, Words);
        using var otherNumber = GpuBigUInt.FromBigInteger(other, 5, Words);
        using var homeNumber = GpuBigUInt.FromBigInteger(home, 5, Words);
        using var otherFloat = new GpuBigFloat(GpuBigUInt.FromBigInteger(other, 5, Words), 0, false);

        using IDisposable expression = name switch
        {
            "Int.SelectAdd.Scalar" => intArray.AsVectorizedEnumerable().SelectAdd(new GpuBigInt(otherNumber, false)),
            "Int.IsEqualTo.Scalar" => new DisposableBool(
                intArray.AsVectorizedEnumerable().IsEqualTo(new GpuBigInt(otherNumber, false))),
            "Int.ScalarTree" => new VectorAddScalarExpression(intArray.AsVectorizedEnumerable(),
                (new GpuBigInt(homeNumber, false) + new GpuBigInt(otherNumber, false)).Node),
            "Float.SelectAdd.Scalar" => floatArray.AsVectorizedEnumerable().SelectAdd(otherFloat),
            "Float.IsEqualTo.Scalar" => new DisposableBool(floatArray.AsVectorizedEnumerable().IsEqualTo(otherFloat)),
            "Int.ArrayLeaf" => otherIntArray.AsVectorizedEnumerable().SelectSqrt(),
            _ => otherFloatArray.AsVectorizedEnumerable().SelectSqrt()
        };

        var root = expression is DisposableBool wrapped ? (object)wrapped.Expression : expression;
        var failure = Assert.Throws<ArgumentException>(() => VectorWorkspaceChecks.ThrowIfOther(root, home));
        Assert.Contains("GpuWorkspace", failure.Message);
        Assert.False(string.IsNullOrEmpty(failure.ParamName));
    }

    private sealed class DisposableBool(IGpuBoolVectorExpression expression) : IDisposable
    {
        public IGpuBoolVectorExpression Expression => expression;

        public void Dispose() => expression.Dispose();
    }
}
