namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Whether a CUDA launcher makes the allocation of its grid scratch, the launch and the release in one call of the
/// Runtime (<c>LaunchDriverCalls.LaunchCooperativeWithScratch</c>), with one change of the stream capture mode.
/// </summary>
internal static class ScratchLaunchPlan
{
    /// <summary>
    /// Whether the launcher does nothing between the launch and the release of the scratch.
    /// </summary>
    /// <remarks>
    /// [WHY] A list of what may join, and every other launcher keeps the separate calls: the managed-array launcher copies
    /// back and waits, the checked build reads the error record, a returned value or a <c>ref</c> / <c>out</c> array is
    /// read back, and a kernel that calls itself notes the launch. Only the launch may run in relaxed mode, never code of
    /// the user, whose unsafe calls the driver would no longer report.
    /// </remarks>
    public static bool JoinsLaunch(in KernelHostModel kernel, bool isDevicePtr, bool isCheckedBuild) =>
        isDevicePtr && !isCheckedBuild &&
        kernel is { GridScratchSlotBytes: > 0, IsCooperative: true, ReturnsValue: false, ReachedRecursion: null } &&
        kernel.Parameters
            .AsStackEnumerable()
            .All(static shape => NeedsNothingAfterTheLaunch(PointerLaunchPlan.Classify(shape)));

    /// <summary>
    /// Whether the <c>Launch{Kernel}Ptr</c> launcher is done with an argument of <paramref name="kind"/> before the launch;
    /// <see langword="false"/> for a kind that is not listed here.
    /// </summary>
    public static bool NeedsNothingAfterTheLaunch(PointerArgumentKind kind) => kind switch
    {
        PointerArgumentKind.Value or PointerArgumentKind.ShadowStruct or PointerArgumentKind.Array or
            PointerArgumentKind.NullableArray or PointerArgumentKind.Reference => true,
        _ => false
    };
}
