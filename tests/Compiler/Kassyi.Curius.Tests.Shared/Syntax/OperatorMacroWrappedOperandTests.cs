using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="OperatorMacroWrappedOperandKernels"/> on the native target (CPU or CUDA), whose values the
/// managed fallback must reproduce (<c>OperatorMacroWrappedOperandManagedTests</c>).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class OperatorMacroWrappedOperandTests : TranspilerTestBase
{
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_WrappedRightOperand_IsTheVariableItNames()
    {
        var o = new int[OperatorMacroWrappedOperandKernels.AndCount];

        OperatorMacroWrappedOperandKernels.LaunchRightOperandKernel(new WrappedValue[1], new WrappedHolder[1],
            new WrappedReadOnlyValue[1], o, 0, blockDimX: 1);

        Assert.Equal(OperatorMacroWrappedOperandCases.Right, o);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_WrappedLeftOperand_IsTheVariableItNames()
    {
        var o = new int[OperatorMacroWrappedOperandKernels.AddCount];

        OperatorMacroWrappedOperandKernels.LaunchLeftOperandKernel(new WrappedValue[1], o, 0, blockDimX: 1);

        Assert.Equal(OperatorMacroWrappedOperandCases.Left, o);
    }
}

/// <summary>The expected values of <see cref="OperatorMacroWrappedOperandKernels"/>.</summary>
internal static class OperatorMacroWrappedOperandCases
{
    // 1 + 2 * 10 = 21, then the right operand is the result itself: 21 + 21 * 100. The cast (index 7) is a copy of 2:
    // 21 + 2 * 100
    public static readonly int[] Right =
        [2121, 2121, 2121, 2121, 2121, 2121, 2121, 221, 2121, 2121, 2121, 2121, 2121, 2121, 2121];

    // 2 + 10 = 12, then the left operand is the result itself: 12 + 12 * 100
    public static readonly int[] Left = [1212, 1212, 1212, 1212];
}
