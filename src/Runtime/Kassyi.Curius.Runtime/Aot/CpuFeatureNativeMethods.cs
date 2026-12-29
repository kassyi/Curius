using System.Runtime.InteropServices;

namespace Kassyi.Curius.Runtime.Aot;

internal static partial class CpuFeatureNativeMethods
{
    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial ulong GetEnabledXStateFeatures();
}
