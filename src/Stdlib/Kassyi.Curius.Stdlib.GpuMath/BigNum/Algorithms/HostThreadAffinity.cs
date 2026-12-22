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
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return SetThreadAffinityMask(GetCurrentThread(), (nuint)mask) != 0;
            }

            if (OperatingSystem.IsLinux())
            {
                // pid 0 is the calling thread; the mask is one cpu_set_t word of 64 processors
                return SchedSetAffinity(0, sizeof(ulong), ref mask) == 0;
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            // A C library that "libc" does not resolve (a musl system) is a platform that does not allow pinning. The
            // caller is a worker thread, where an unhandled exception would end the process.
            return false;
        }

        return false;
    }

    /// <summary>
    /// Pins the calling worker thread to <paramref name="processor"/> as <see cref="PinCurrentThread"/> does, and runs
    /// it above normal priority only when the pin held; an unpinned worker runs at normal priority.
    /// </summary>
    /// <returns><see langword="true"/> when the thread is pinned.</returns>
    public static bool PinWorker(int processor)
    {
        var pinned = PinCurrentThread(processor);
        // A waiting worker gives its processor away with Thread.Yield, which only lets a thread of the same or a higher
        // priority run. An unpinned worker above normal priority can share a processor with the normal thread it
        // waits for and starve it: two such waiters left that thread 11 % of the processor, with gaps of 233 ms
        Thread.CurrentThread.Priority = pinned ? ThreadPriority.AboveNormal : ThreadPriority.Normal;
        return pinned;
    }

    /// <summary>
    /// Reads the logical processors 0 to 63 that this process may use (on Windows, of its processor group), as a mask.
    /// </summary>
    /// <returns><see langword="false"/> when the platform does not tell.</returns>
    public static bool TryGetProcessMask(out ulong mask)
    {
        mask = 0;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (GetProcessAffinityMask(GetCurrentProcess(), out var process, out _) == 0)
                {
                    return false;
                }

                mask = process;
                return mask != 0;
            }

            if (OperatingSystem.IsLinux())
            {
                // The kernel refuses a set smaller than its own CPU mask, which a distribution kernel sizes for 8192
                // processors; only the first word is used
                var words = new ulong[128];
                if (SchedGetAffinity(0, (nuint)(words.Length * sizeof(ulong)), words) < 0)
                {
                    return false;
                }

                mask = words[0];
                return mask != 0;
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            // As in PinCurrentThread: a C library that "libc" does not resolve tells nothing
            return false;
        }

        return false;
    }

    // extern [DllImport] and not partial [LibraryImport]: the diagnostic audit of the standard library compiles these
    // sources without the LibraryImport generator, where a partial declaration has no implementation (CS8795). Every
    // parameter here is blittable, so the two attributes marshal alike.
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nuint SetThreadAffinityMask(nint thread, nuint mask);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetProcessAffinityMask(nint process, out nuint processMask, out nuint systemMask);

    [DllImport("libc", EntryPoint = "sched_setaffinity", ExactSpelling = true)]
    private static extern int SchedSetAffinity(int pid, nuint size, ref ulong mask);

    [DllImport("libc", EntryPoint = "sched_getaffinity", ExactSpelling = true)]
    private static extern int SchedGetAffinity(int pid, nuint size, [Out] ulong[] mask);
}
