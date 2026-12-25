using Kassyi.Curius.Compiler.Marshaling;

namespace Kassyi.Curius.Tests.Shared.Marshaling;

/// <summary>
/// Verifies which launchers join the grid scratch with the launch (<see cref="ScratchLaunchPlan"/>): the ones that the
/// plan lists, and no other, also for a kind of argument that is added later.
/// </summary>
[Category(TestCategory.Compiler)]
public class ScratchLaunchPlanTests
{
    // Every kind has a row, so a new kind fails here until it is judged
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void NeedsNothingAfterTheLaunch_EveryKind_IsJudged()
    {
        var expected = new Dictionary<PointerArgumentKind, bool>
        {
            [PointerArgumentKind.Value] = true,
            [PointerArgumentKind.ShadowStruct] = true,
            [PointerArgumentKind.Array] = true,
            [PointerArgumentKind.NullableArray] = true,
            [PointerArgumentKind.ArrayReference] = false,
            [PointerArgumentKind.Reference] = true
        };

        Assert.Equal(
            expected.OrderBy(static pair => pair.Key),
            Enum.GetValues<PointerArgumentKind>()
                .Order()
                .Select(static kind => KeyValuePair.Create(kind, ScratchLaunchPlan.NeedsNothingAfterTheLaunch(kind))));
    }

    // mutant: ScratchLaunchPlan.cs:NeedsNothingAfterTheLaunch `_ => false` made true
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(-1)]
    [InlineData(99)]
    public void NeedsNothingAfterTheLaunch_UnlistedKind_IsRefused(int kind) =>
        Assert.False(ScratchLaunchPlan.NeedsNothingAfterTheLaunch((PointerArgumentKind)kind));

    // Each condition alone keeps the calls apart
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void JoinsLaunch_OneConditionMissing_KeepsTheCallsApart()
    {
        var kernel = CreateHost("PlainKernel");

        Assert.True(ScratchLaunchPlan.JoinsLaunch(kernel, isDevicePtr: true, isCheckedBuild: false));
        Assert.False(ScratchLaunchPlan.JoinsLaunch(kernel, isDevicePtr: false, isCheckedBuild: false));
        Assert.False(ScratchLaunchPlan.JoinsLaunch(kernel, isDevicePtr: true, isCheckedBuild: true));
        KernelHostModel[] others =
        [
            kernel with { GridScratchSlotBytes = 0 },
            kernel with { IsCooperative = false },
            kernel with { ReturnTypeName = "int" },
            kernel with { ReachedRecursion = "'Depth'" },
            kernel with { Parameters = CreateHost("SlotKernel").Parameters }
        ];
        Assert.All(others, static other =>
            Assert.False(ScratchLaunchPlan.JoinsLaunch(other, isDevicePtr: true, isCheckedBuild: false)));
    }

    private static KernelHostModel CreateHost(string kernel)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Transpiler/Emission/ScratchLaunchShapeKernels.cu.cs"));
        var type = compilation.GetTypeByMetadataName("Kassyi.Curius.Tests.TestCases.Emission.ScratchLaunchShapeKernels")
            ?? throw new InvalidOperationException("The test case has no kernel class.");
        var method = type.GetMembers(kernel)
            .OfType<IMethodSymbol>()
            .Single();

        // Without a semantic model the host model has no scratch
        return KernelHostModel.Create(method, default) with { GridScratchSlotBytes = 16 };
    }
}
