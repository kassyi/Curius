#nullable enable
namespace Kassyi.Curius.Tests.Shared.Transpiler;

// Which launchers allocate, launch and free the grid scratch of AsParallel() in one call of the Runtime
// (TestCases/Transpiler/Emission/ScratchLaunchShapeKernels.cu.cs)
public partial class EmissionShapeTests
{
    private const string JoinedLaunch = "LaunchDriverCalls.LaunchCooperativeWithScratch(";

    // Only a pointer launcher of the release build that has nothing to do between the launch and the release. Every other
    // launcher keeps the three calls, so that no code between them runs in relaxed capture mode
    // mutant: ScratchLaunchPlan.cs:JoinsLaunch `isDevicePtr && ` removed (the array launchers)
    // mutant: ScratchLaunchPlan.cs:JoinsLaunch `!isCheckedBuild && ` removed (the checked build)
    // mutant: ScratchLaunchPlan.cs:JoinsLaunch `, ReturnsValue: false` removed (LaunchResultKernelPtr)
    // mutant: ScratchLaunchPlan.cs:JoinsLaunch `, ReachedRecursion: null` removed (LaunchRecursiveKernelPtr)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LaunchPlainKernelPtr", true)]
    [InlineData("LaunchKindsKernelPtr", true)]
    [InlineData("LaunchResultKernelPtr", false)]
    [InlineData("LaunchSlotKernelPtr", false)]
    [InlineData("LaunchRecursiveKernelPtr", false)]
    [InlineData("LaunchPlainKernel", false)]
    [InlineData("LaunchKindsKernel", false)]
    [InlineData("LaunchResultKernel", false)]
    [InlineData("LaunchSlotKernel", false)]
    [InlineData("LaunchRecursiveKernel", false)]
    public void CudaLauncher_WithAGridScratch_JoinsTheLaunchOnlyWithNothingAfterIt(string name, bool joins)
    {
        AssertScratchLaunch(name, joins, isCheckedBuild: false);
        AssertScratchLaunch(name, joins: false, isCheckedBuild: true);
    }

    // The whole call: the scratch and its size, then the arguments of the launch, inside the check of the result, which
    // throws after the mode of the thread is restored
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaLauncher_ThatJoinsTheScratch_ThrowsTheResultOfTheCall()
    {
        var launcher = PointerLauncher(Generate("ScratchLaunchShapeKernels", "Cuda"), "LaunchPlainKernelPtr").ToString();

        AssertContainsLines(launcher,
            "__curius_kernel_params[2] = &d___curius_grid_scratch;",
            "__curius_kernel_params[3] = &__curius_epoch;",
            "global::Kassyi.Curius.Runtime.Aot.CooperativeLaunchLimit.ThrowIfError(" +
            $"global::Kassyi.Curius.Runtime.Aot.{JoinedLaunch}",
            "&d___curius_grid_scratch, " +
            "(global::System.IntPtr)(((long)gridDimX * gridDimY * gridDimZ + 1) * 16), // Scratch",
            "__curius_hfunc,",
            "gridDimX, gridDimY, gridDimZ, // Grid dim",
            "blockDimX, blockDimY, blockDimZ, // Block dim",
            "sharedMemBytes, // Shared mem",
            "hStream, // Stream",
            "__curius_kernel_params",
            "),",
            "__curius_hfunc, gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, sharedMemBytes, " +
            "\"ScratchLaunchShapeKernels.PlainKernel\");");
    }

    // mutant: ScratchLaunchPlan.cs:JoinsLaunch `GridScratchSlotBytes: > 0, ` removed
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaLauncher_OfACooperativeKernelWithoutAScratch_CallsTheDriver()
    {
        var launcher = PointerLauncher(Generate("ScratchLaunchShapeKernels", "Cuda"), "LaunchNoScratchKernelPtr")
            .ToString();

        Assert.Contains("CudaDriverApi.cuLaunchCooperativeKernel(", launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("LaunchDriverCalls.", launcher, StringComparison.Ordinal);
    }

    private static void AssertScratchLaunch(string name, bool joins, bool isCheckedBuild)
    {
        var generated = Generate("ScratchLaunchShapeKernels", "Cuda", isCheckedBuild: isCheckedBuild);
        var launcher = PointerLauncher(generated, name).ToString();

        var (joined, separate) = joins ? (1, 0) : (0, 1);
        Assert.Equal(joined, CountOccurrences(launcher, JoinedLaunch));
        Assert.Equal(separate, CountOccurrences(launcher, "CudaDriverApi.cuLaunchCooperativeKernel("));
        Assert.Equal(separate, CountOccurrences(launcher, "LaunchDriverCalls.Allocate(out d___curius_grid_scratch, "));
        Assert.Equal(separate, CountOccurrences(launcher, "LaunchDriverCalls.Free(d___curius_grid_scratch, hStream)"));
    }
}
