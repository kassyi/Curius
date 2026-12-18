namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Pins the calling thread to one logical processor, on Windows and Linux. Pinning only places work; it never changes a
/// result, so a platform or a processor where it fails leaves the thread where the scheduler puts it.
/// </summary>
internal static class HostThreadAffinity
{
    /// <summary>
    /// Pins the calling thread to the logical processor <paramref name="processor"/>, from 0 to 63 (31 in a 32-bit
    /// process). On Windows with several processor groups the number counts inside the thread's current group.
    /// </summary>
    /// <returns><see langword="true"/> when the thread is pinned; <see langword="false"/> when the platform or the
    /// processor number does not allow it.</returns>
    public static bool PinCurrentThread(int processor)
    {
        // Environment.ProcessorCount counts the processors this process may use, which need not start at 0, so only the
        // system can tell whether the number is valid
        if (processor < 0 || processor >= 8 * nuint.Size)
        {
            return false;
        }

        var mask = 1UL << processor;
        if (OperatingSystem.IsWindows())
        {
            return SetThreadAffinityMask(GetCurrentThread(), (nuint)mask) != 0;
        }

        if (OperatingSystem.IsLinux())
        {
            // pid 0 is the calling thread; the mask is one cpu_set_t word of 64 processors
            return SchedSetAffinity(0, sizeof(ulong), ref mask) == 0;
        }

        return false;
    }

    // extern [DllImport] and not partial [LibraryImport], for the same reason as the generated native bindings
    // (NativeBindingEmitter): the LibraryImport generator never sees another generator's view of the library, so the
    // partial declarations stay unimplemented wherever the library is compiled without it, as the diagnostic audit of
    // the standard library does (CS8795). Every parameter here is blittable, so the two attributes marshal alike.
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nuint SetThreadAffinityMask(nint thread, nuint mask);

    [DllImport("libc", EntryPoint = "sched_setaffinity", ExactSpelling = true)]
    private static extern int SchedSetAffinity(int pid, nuint size, ref ulong mask);
}
