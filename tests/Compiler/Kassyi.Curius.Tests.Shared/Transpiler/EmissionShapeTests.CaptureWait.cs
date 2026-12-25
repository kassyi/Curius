#nullable enable
namespace Kassyi.Curius.Tests.Shared.Transpiler;

// Whether a launcher waits for its stream while the stream is being captured into a CUDA graph, and the order of its
// allocations (TestCases/Transpiler/Emission/CaptureWaitShapeKernels.cu.cs)
public partial class EmissionShapeTests
{
    // The launcher tells LaunchErrorRecords.NextLaunchEpoch, which refuses such a launch. A launcher that the driver
    // accepts on a capturing stream must not say so: the managed-array launcher of the checked build waits only for what
    // it copies, and a Ptr launcher only for a result or a slot
    // mutant: KernelLaunchEmitter.cs:AlwaysWaitsDuringCapture `!isCheckedBuild || ` removed (the release array rows)
    // mutant: KernelLaunchEmitter.cs:AlwaysWaitsDuringCapture `(!isCheckedBuild || <by reference>)` made true (the
    // checked array rows)
    // mutant: KernelLaunchEmitter.cs:AlwaysWaitsDuringCapture `IsInReference: false, ` removed (the in rows)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LaunchScalarKernel", "true, true", "true, false")]
    [InlineData("LaunchArraysKernel", "true, true", "true, (a?.Length ?? 0) > 0 || b.Length > 0")]
    [InlineData("LaunchHeldKernel", "true, true", "true, false")]
    [InlineData("LaunchRefKernel", "true, true", "true, true")]
    [InlineData("LaunchInKernel", "true, true", "true, (a?.Length ?? 0) > 0")]
    [InlineData("LaunchInStructKernel", "true, true", "true, (a?.Length ?? 0) > 0")]
    [InlineData("LaunchHeldInKernel", "true, true", "true, false")]
    [InlineData("LaunchHeldInBarrierKernel", "true, true", "true, false")]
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

    // Arguments that overlap share one copy, which waits. Only the launcher that did not refuse every captured launch
    // asks again, and before it copies
    // mutant: KernelLaunchEmitter.cs:RefusesOverlapDuringCapture returns false
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("LaunchInKernel", true)]
    [InlineData("LaunchHeldInKernel", true)]
    [InlineData("LaunchHeldInBarrierKernel", true)]
    [InlineData("LaunchRefKernel", false)]
    public void CudaLauncher_RefusesOverlappingArgumentsDuringACaptureBeforeItCopiesThem(string name, bool asksInCheckedBuild)
    {
        const string Refusal = "LaunchDriverCalls.ThrowIfCapturing(hStream, \"CaptureWaitShapeKernels.";
        const string Copy = "__curius_aliases.CopyToDevice(";
        var release = PointerLauncher(Generate("CaptureWaitShapeKernels", "Cuda"), name).ToString();
        var checkedBuild = PointerLauncher(
            Generate("CaptureWaitShapeKernels", "Cuda", isCheckedBuild: true), name).ToString();

        Assert.Contains(Copy, release, StringComparison.Ordinal);
        Assert.DoesNotContain(Refusal, release, StringComparison.Ordinal);
        var refusal = checkedBuild.IndexOf(Refusal, StringComparison.Ordinal);
        Assert.Equal(asksInCheckedBuild, refusal >= 0);
        Assert.True(checkedBuild.IndexOf(Copy, StringComparison.Ordinal) > refusal, checkedBuild);
    }

    // On a captured stream the epoch of a kernel that waits at a grid barrier adds a node to the graph, so a launch that
    // is refused for its arguments takes none before. The other launchers take it before they allocate anything
    // mutant: KernelLaunchEmitter.cs:TakesEpochAfterGroups returns false (the barrier row)
    // mutant: KernelLaunchEmitter.cs:TakesEpochAfterGroups `PassesFunctionForEpoch(kernel) && ` removed (the other row)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LaunchHeldInKernel", false)]
    [InlineData("LaunchHeldInBarrierKernel", true)]
    public void CudaLauncher_TakesTheEpochOfABarrierKernelAfterItRefusedOverlappingArguments(string name,
        bool afterTheGroups)
    {
        var checkedBuild = PointerLauncher(
            Generate("CaptureWaitShapeKernels", "Cuda", isCheckedBuild: true), name).ToString();
        var epoch = checkedBuild.IndexOf("NextLaunchEpoch(", StringComparison.Ordinal);
        var groups = checkedBuild.IndexOf("__curius_aliases.CopyToDevice(", StringComparison.Ordinal);
        var use = checkedBuild.IndexOf("] = &__curius_epoch;", StringComparison.Ordinal);

        Assert.True(epoch >= 0 && groups >= 0 && use > epoch, checkedBuild);
        Assert.Equal(afterTheGroups, epoch > groups);
    }

    // The allocation joins the copy only where nothing but a fixed statement comes between them. The conversion of the
    // elements and the Span that the copy pins (of a Memory<T>, which calls MemoryManager<T>.GetSpan) stay after it, so
    // that a failed allocation throws before either
    // mutant: KernelLaunchEmitter.cs:WriteArrayAllocationAndCopyIn ` && PinsWithoutUserCode(shape.Container)` removed (the
    // Memory row)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LaunchArrayOrderKernel", null)]
    [InlineData("LaunchSpanOrderKernel", null)]
    [InlineData("LaunchSegmentOrderKernel", null)]
    [InlineData("LaunchMemoryOrderKernel", " = a.Span)")]
    [InlineData("LaunchConvertedOrderKernel", "Marshal_CaptureWaitHolder(ref __curius_host_0[")]
    public void CudaLauncher_AllocatesBeforeItConvertsOrRunsUserCode(string name, string? work)
    {
        const string Calls = "LaunchDriverCalls.";
        var launcher = PointerLauncher(Generate("CaptureWaitShapeKernels", "Cuda"), name).ToString();
        var joined = launcher.IndexOf($"{Calls}AllocateAndCopy(out __curius_d_0, ", StringComparison.Ordinal);
        var allocation = launcher.IndexOf($"{Calls}Allocate(out __curius_d_0, ", StringComparison.Ordinal);
        if (work is null)
        {
            Assert.True(joined >= 0 && allocation < 0, launcher);
            return;
        }

        Assert.True(allocation >= 0 && joined < 0, launcher);
        var between = launcher.IndexOf(work, allocation, StringComparison.Ordinal);
        var copy = launcher.IndexOf($"{Calls}CopyToDevice(__curius_d_0, ", allocation, StringComparison.Ordinal);
        Assert.True(between >= 0 && copy > between, launcher);
    }

    private static void AssertEpochArguments(string name, string arguments, bool isCheckedBuild)
    {
        var generated = Generate("CaptureWaitShapeKernels", "Cuda", isCheckedBuild: isCheckedBuild);
        var launcher = PointerLauncher(generated, name).ToString();

        Assert.Contains($"NextLaunchEpoch(hStream, {arguments}, \"CaptureWaitShapeKernels.", launcher,
            StringComparison.Ordinal);
    }
}
