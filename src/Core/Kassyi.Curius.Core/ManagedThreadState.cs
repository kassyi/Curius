namespace Kassyi.Curius.Core;

// The thread context of ManagedGpuContext on one host thread, as a launch finds it when it begins (InitializeGrid) and
// gives it back when it ends (EndGrid): a launch can begin while another one steps a GPU thread on the same host
// thread, when that step runs a static initializer that launches a kernel
internal readonly record struct ManagedThreadState(
    bool IsActive,
    GpuThreadContext Coordinates,
    bool GridSyncRequested,
    bool BlockBarrierRequested,
    ulong TypeKeySalt,
    bool IsCSharpExecution,
    bool RunsAsManagedFallback);
