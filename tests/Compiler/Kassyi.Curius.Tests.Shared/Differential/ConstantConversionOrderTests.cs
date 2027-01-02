#nullable enable
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A user-defined conversion of a constant argument runs before the arguments after it, also when a barrier in the
/// callee splits the call.
/// </summary>
/// <remarks>
/// m[0] is 7 until the conversion writes 9. Not on the managed path: the conversion gets only the constant and finds the
/// memory through shared memory, which a device function cannot use there.
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class ConstantConversionOrderTests
{
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(ConstantConversionForm.Argument, 19)]
    [InlineData(ConstantConversionForm.Parenthesized, 19)]
    [InlineData(ConstantConversionForm.ConstantExpression, 19)]
    [InlineData(ConstantConversionForm.LocalConstant, 19)]
    [InlineData(ConstantConversionForm.NamedInOrder, 19)]
    [InlineData(ConstantConversionForm.TwoConstants, 129)]
    [InlineData(ConstantConversionForm.NullConstant, 79)]
    [InlineData(ConstantConversionForm.NullableParameter, 19)]
    [InlineData(ConstantConversionForm.InParameter, 19)]
    [InlineData(ConstantConversionForm.Assignment, 519)]
    [InlineData(ConstantConversionForm.Deconstruction, 519)]
    [InlineData(ConstantConversionForm.AfterTheRead, 71)]
    [InlineData(ConstantConversionForm.NamedAfterTheRead, 17)]
    public void ConstantArgument_WritingConversion_RunsInCSharpOrder(ConstantConversionForm form, int expected)
    {
        var (o, memory) = (new int[1], new int[2]);
        ConstantConversionOrderKernels.LaunchConstantConversionKernel(o, memory, (int)form, gridDimX: 1, blockDimX: 1);
        Assert.Equal(expected, o[0]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ConstantArgument_WritingConversionBesideTheActiveMask_RunsInCSharpOrder()
    {
        var (o, memory) = (new int[1], new int[2]);
        ConstantConversionOrderKernels.LaunchConstantConversionWithActiveMaskKernel(o, memory, gridDimX: 1, blockDimX: 1);
        Assert.Equal(19, o[0]);
    }
}
