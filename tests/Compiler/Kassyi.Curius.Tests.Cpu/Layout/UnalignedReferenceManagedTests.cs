using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>The scenarios of <see cref="UnalignedReferenceTests"/> on the managed path.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Collection(TestCollections.GlobalStateSequential)]
public class UnalignedReferenceManagedTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(UnalignedReferenceScenarios.Numbers), MemberType = typeof(UnalignedReferenceScenarios))]
    public void UnalignedReference_ManagedExecution_GivesTheCSharpValues(int scenario) =>
        UnalignedReferenceScenarios.Run(scenario, ManagedKernelRun.Run);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void UnalignedReference_ManagedKernelWithBarriers_GivesTheCSharpValues() =>
        UnalignedReferenceScenarios.RunKernelBody(ManagedKernelRun.Run);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void UnalignedReference_ManagedOperatorMacro_GivesTheSum() =>
        UnalignedReferenceScenarios.RunOperatorMacro(ManagedKernelRun.Run);

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UnalignedReference_ManagedNullableAndLargeStruct_GiveTheCSharpValues() =>
        UnalignedReferenceScenarios.RunExtra(ManagedKernelRun.Run);
}
