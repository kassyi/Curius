namespace Kassyi.Curius.Core;

public static partial class ManagedGpuContext
{
    private static ManagedThreadState CaptureThreadState() => new(
        IsActive,
        new GpuThreadContext(
            ThreadIdxX, ThreadIdxY, ThreadIdxZ,
            BlockIdxX, BlockIdxY, BlockIdxZ,
            BlockDimX, BlockDimY, BlockDimZ,
            GridDimX, GridDimY, GridDimZ),
        GridSyncRequested,
        BlockBarrierRequested,
        s_currentTypeKeySalt,
        IsCSharpExecution,
        RunsAsManagedFallback);

    private static void RestoreThreadState(in ManagedThreadState state)
    {
        SetThreadContext(state.Coordinates);
        IsActive = state.IsActive;
        GridSyncRequested = state.GridSyncRequested;
        BlockBarrierRequested = state.BlockBarrierRequested;
        s_currentTypeKeySalt = state.TypeKeySalt;
        IsCSharpExecution = state.IsCSharpExecution;
        RunsAsManagedFallback = state.RunsAsManagedFallback;
    }
}
