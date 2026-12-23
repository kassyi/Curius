namespace Kassyi.Curius.Tests.Shared.Transpiler;

// Whether a launcher waits for its stream while the stream is being captured into a CUDA graph
// (TestCases/Transpiler/Emission/CaptureWaitShapeKernels.cu.cs)
public partial class EmissionShapeTests
{
    // The launcher tells LaunchErrorRecords.NextLaunchEpoch, which refuses such a launch. A launcher that the driver
    // accepts on a capturing stream must not say so: the managed-array launcher of the checked build waits only for what
    // it copies, and a Ptr launcher only for a result or a slot
    // mutant: KernelLaunchEmitter.cs:AlwaysWaitsDuringCapture `!isCheckedBuild || ` removed (the release array rows)
    // mutant: KernelLaunchEmitter.cs:AlwaysWaitsDuringCapture `(!isCheckedBuild || <by reference>)` made true (the
    // checked array rows)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LaunchScalarKernel", "true, true", "true, false")]
    [InlineData("LaunchArraysKernel", "true, true", "true, (a?.Length ?? 0) > 0 || b.Length > 0")]
    [InlineData("LaunchHeldKernel", "true, true", "true, false")]
    [InlineData("LaunchRefKernel", "true, true", "true, true")]
    [InlineData("LaunchResultKernel", "true, true", "true, true")]
    [InlineData("LaunchSlotKernel", "true, true", "true, true")]
    [InlineData("LaunchScalarKernelPtr", "false, false", "true, false")]
    [InlineData("LaunchArraysKernelPtr", "false, false", "true, false")]
    [InlineData("LaunchHeldKernelPtr", "false, false", "true, false")]
    [InlineData("LaunchRefKernelPtr", "false, false", "true, false")]
    [InlineData("LaunchResultKernelPtr", "false, true", "true, true")]
    [InlineData("LaunchSlotKernelPtr", "true, true", "true, true")]
    public void CudaLauncher_TakesItsEpochWithWhetherItWaitsDuringACapture(string name, string release, string checkedBuild)
    {
        AssertEpochArguments(name, release, isCheckedBuild: false);
        AssertEpochArguments(name, checkedBuild, isCheckedBuild: true);
    }

    private static void AssertEpochArguments(string name, string arguments, bool isCheckedBuild)
    {
        var generated = Generate("CaptureWaitShapeKernels", "Cuda", isCheckedBuild: isCheckedBuild);
        var launcher = PointerLauncher(generated, name).ToString();

        Assert.Contains($"NextLaunchEpoch(hStream, {arguments}, \"CaptureWaitShapeKernels.", launcher,
            StringComparison.Ordinal);
    }
}
