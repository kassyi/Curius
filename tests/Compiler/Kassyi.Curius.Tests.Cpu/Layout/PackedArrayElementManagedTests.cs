using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// The scenarios of <see cref="PackedArrayElementTests"/> on the managed fallback, which runs the C# body: the third path,
/// next to the native CPU and CUDA ones, that must give the same values.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Collection(TestCollections.GlobalStateSequential)]
public class PackedArrayElementManagedTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(PackedArrayElementScenarios.Names), MemberType = typeof(PackedArrayElementScenarios))]
    public void PackedArrayElement_ManagedExecution_GivesTheCSharpValues(string scenario) =>
        PackedArrayElementScenarios.Run(scenario, ManagedKernelRun.Run);

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(PackedArrayElementScenarios.BoundaryNames), MemberType = typeof(PackedArrayElementScenarios))]
    public void PackedArrayElement_ManagedExecutionOfABoundaryForm_GivesTheCSharpValues(string scenario) =>
        PackedArrayElementScenarios.Run(scenario, ManagedKernelRun.Run);
}
