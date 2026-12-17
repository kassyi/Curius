namespace Kassyi.Curius.Runtime.Aot;

/// <summary>
/// The OpenMP runtime of MSVC (<c>vcomp140.dll</c>), which the native CPU modules built with MSVC run on.
/// </summary>
internal static partial class MsvcOpenMpRuntime
{
    private const string FileName = "vcomp140.dll";

    // GET_MODULE_HANDLE_EX_FLAG_PIN: the module stays loaded until the process ends
    private const uint PinFlag = 0x00000001;

    /// <summary>
    /// Keeps the runtime loaded until the process ends, if this process has loaded it; otherwise does nothing.
    /// </summary>
    /// <remarks>
    /// Call it before a native module is freed. The worker threads of a finished parallel region stay in the runtime
    /// and wait for the next one, and freeing the last module that uses the runtime would unload it under them: the
    /// process would crash.
    /// </remarks>
    public static void KeepLoaded()
    {
        if (OperatingSystem.IsWindows())
        {
            // False means that no module of this process uses the runtime, so there is nothing to keep
            _ = NativeMethods.GetModuleHandleEx(PinFlag, FileName, out _);
        }
    }

    private static partial class NativeMethods
    {
        [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleExW", StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetModuleHandleEx(uint flags, string moduleName, out IntPtr module);
    }
}
