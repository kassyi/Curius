using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="OperatorMacroWrappedOperandKernels"/> on the managed fallback. The values are those of
/// <see cref="OperatorMacroWrappedOperandTests"/>.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class OperatorMacroWrappedOperandManagedTests : TranspilerTestBase
{
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_ManagedWrappedRightOperand_IsTheVariableItNames()
    {
        var o = new int[OperatorMacroWrappedOperandKernels.AndCount];

        ManagedKernelRun.Run(() => OperatorMacroWrappedOperandKernels.LaunchRightOperandKernel(new WrappedValue[1],
            new WrappedHolder[1], new WrappedReadOnlyValue[1], o, 0, blockDimX: 1));

        Assert.Equal(OperatorMacroWrappedOperandCases.Right, o);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Expand_ManagedWrappedLeftOperand_IsTheVariableItNames()
    {
        var o = new int[OperatorMacroWrappedOperandKernels.AddCount];

        ManagedKernelRun.Run(() =>
            OperatorMacroWrappedOperandKernels.LaunchLeftOperandKernel(new WrappedValue[1], o, 0, blockDimX: 1));

        Assert.Equal(OperatorMacroWrappedOperandCases.Left, o);
    }
}
