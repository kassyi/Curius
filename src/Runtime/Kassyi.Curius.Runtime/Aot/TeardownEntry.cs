namespace Kassyi.Curius.Runtime.Aot;

/// <summary>The result of <see cref="GpuKernelLoader.TryEnterForTeardown"/>.</summary>
internal enum TeardownEntry
{
    /// <summary>The context is current on the thread; the caller disposes the returned scope.</summary>
    Entered,

    /// <summary>The thread runs on the CPU (<see cref="GpuKernelLoader.ForceCpuFallback"/>): no context to enter.</summary>
    CpuFallback,

    /// <summary>The driver is older than the CUDA 13.0 driver: the device must not be touched.</summary>
    UnsupportedDriver,

    /// <summary>The primary context was reset: the device objects of Curius went with it.</summary>
    GlobalContextReset,

    /// <summary>The context could not be made current for another reason; the failure is returned.</summary>
    Failed,
}
