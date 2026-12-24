using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="OperatorMacroArgumentKernels"/> on the native target (CPU or CUDA), whose values the
/// managed fallback must reproduce (<c>OperatorMacroArgumentManagedTests</c>).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class OperatorMacroArgumentTests : TranspilerTestBase
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Expand_InOperand_IsPassed()
    {
        var result = new int[1];

        OperatorMacroArgumentKernels.LaunchInArgumentKernel(result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.InArgument, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_InOperandBeforeInnerWrite_IsReadThroughItsVariable()
    {
        InValue[] values = [new InValue(3), new InValue(5)];
        var result = new int[2];

        OperatorMacroArgumentKernels.LaunchInSpillKernel(values, result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.InSpill, new[] { result[0], result[1], values[0].V, values[1].V });
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_RefResultBeforeInnerCall_IsElementChosenFirst()
    {
        var values = new SpillValue[2];
        var calls = new int[1];

        OperatorMacroArgumentKernels.LaunchRefSpillKernel(values, calls, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.RefSpill, new[] { values[0].V, values[1].V, calls[0] });
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Expand_OutResult_IsAssignedByTarget()
    {
        var result = new int[2];

        OperatorMacroArgumentKernels.LaunchOutResultKernel(result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.OutResult, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_InOperandReturnedByReferenceBeforeInnerWrite_IsReadThroughReference()
    {
        InValue[] values = [new InValue(3), new InValue(5)];
        var result = new int[2];

        OperatorMacroArgumentKernels.LaunchRefCallSpillKernel(values, result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.InSpill, new[] { result[0], result[1], values[0].V, values[1].V });
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_SharedMemoryInOperandBeforeInnerWrite_IsReadThroughElement()
    {
        var result = new int[3];

        OperatorMacroArgumentKernels.LaunchSharedRefSpillKernel(result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.SharedSpill, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Expand_AutoPropertyTargetAndOperand_UsesStorage()
    {
        var result = new int[5];

        OperatorMacroArgumentKernels.LaunchPropertyTargetKernel(result, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.PropertyTarget, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_ValueOperandOfTheTargetVariable_IsACopy()
    {
        AliasValue[] values = [new AliasValue(1), new AliasValue(10)];
        var result = new int[8];

        OperatorMacroArgumentKernels.LaunchValueOperandKernel(values, result, 1, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.ValueOperand, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_ValueOperandBeforeAWriteOfItsVariable_IsCopiedFirst()
    {
        var result = new int[7];

        OperatorMacroArgumentKernels.LaunchValueOperandSpillKernel(result, 1, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.ValueOperandSpill, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_CheckedOperand_IsTheVariableItNames()
    {
        var result = new int[5];

        OperatorMacroArgumentKernels.LaunchCheckedOperandKernel(result, 1, blockDimX: 1);

        Assert.Equal(OperatorMacroArgumentCases.CheckedOperand, result);
    }
}

/// <summary>The expected values of <see cref="OperatorMacroArgumentKernels"/>.</summary>
internal static class OperatorMacroArgumentCases
{
    // 1 * 10 + 2
    public static readonly int[] InArgument = [12];

    // a & b = 12 writes values[0] = 7 first; the outer target reads values[0] through its in parameter: 7 * 10 + 12
    // (42 if the element were copied before the inner call); two calls; values[1] untouched
    public static readonly int[] InSpill = [82, 2, 7, 5];

    // values[0] = 1 * 10 + (2 * 10 + 3), values[1] untouched, two calls
    public static readonly int[] RefSpill = [33, 0, 2];

    // 4 + 4, 5 + 5
    public static readonly int[] OutResult = [8, 10];

    // a | b = 12 writes shared[0] = 7 first; the outer target reads shared[0] through its in parameter: 7 * 10 + 12 (42
    // if the element were copied before the inner call); shared[0] written again, shared[1] untouched
    public static readonly int[] SharedSpill = [82, 7, 5];

    // h.P = x + y: 1 + 10 = 11, then 11 + 1 * 100. h.P = h.P + y: 111 + 10 = 121, then left is the result itself:
    // 121 + 121 * 100 (11221 if left were a copy). o.Holder.P = x + y as the first; h.P = o.Auto.P + y reads a copy
    // of o.Holder: 121 + 111 * 100. The device function: as the first
    public static readonly int[] PropertyTarget = [111, 12221, 111, 11221, 111];

    // Left is a copy of 1 and right is 10: 1 + 10 = 11, then 11 + 1 * 100 (1111 if left were the result itself)
    public static readonly int[] ValueOperand = [111, 111, 111, 111, 111, 111, 111, 111];

    // Left is a copy of 1, made before right writes 6 to its variable and returns 6: 1 + 6 = 7, then 7 + 1 * 100 (612
    // if left were read after the write)
    public static readonly int[] ValueOperandSpill = [107, 107, 107, 107, 107, 107, 107];

    // left is the variable that the target has written: 1 + 10 = 11, then 11 + 11 * 100; a conditional operand is a
    // copy of 1: 11 + 1 * 100
    public static readonly int[] CheckedOperand = [1111, 1111, 111, 1111, 111];
}
