using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// A <c>ref</c>, <c>out</c> or <c>in</c> argument, a ref local, a returned reference or a receiver that names a member of
/// a packed struct at an offset its alignment does not divide gives the values C# gives (#877), on the path of the build
/// (native CPU or CUDA). The managed path runs the same scenarios in <c>UnalignedReferenceManagedTests</c>.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
public class UnalignedReferenceTests
{
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(UnalignedReferenceScenarios.Numbers), MemberType = typeof(UnalignedReferenceScenarios))]
    public void UnalignedReference_EachForm_GivesTheCSharpValues(int scenario) =>
        UnalignedReferenceScenarios.Run(scenario, static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void UnalignedReference_InAKernelWithBarriers_GivesTheCSharpValues() =>
        UnalignedReferenceScenarios.RunKernelBody(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void UnalignedReference_AsAnOperandOfAnOperatorMacro_GivesTheSum() =>
        UnalignedReferenceScenarios.RunOperatorMacro(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void UnalignedReference_ToNullableAndLargeStructs_GivesTheCSharpValues() =>
        UnalignedReferenceScenarios.RunExtra(static launch => launch());
}
