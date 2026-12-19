using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace Kassyi.Curius.Runtime.Aot;

/// <summary>
/// The CPU feature words that decide whether a native CPU module built for an x86-64 level can run: three CPUID words
/// and the XCR0 state mask the operating system enabled.
/// </summary>
/// <param name="Leaf1Ecx">ECX of CPUID leaf 1.</param>
/// <param name="Leaf7Ebx">EBX of CPUID leaf 7, sub-leaf 0.</param>
/// <param name="Ext1Ecx">ECX of CPUID leaf 0x80000001.</param>
/// <param name="Xcr0">The XSAVE state components the operating system enabled (the value XGETBV reads for XCR0).</param>
internal readonly record struct CpuFeatureWords(uint Leaf1Ecx, uint Leaf7Ebx, uint Ext1Ecx, ulong Xcr0)
{
    /// <summary>
    /// Whether this process runs on an x86 or x64 CPU. It is the process architecture and not
    /// <c>X86Base.IsSupported</c>, which <c>DOTNET_EnableHWIntrinsic=0</c> turns off while <c>X86Base.CpuId</c> keeps working.
    /// </summary>
    public static bool IsX86Process =>
        RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.X86;

    /// <summary>
    /// Reads the words from this CPU. A leaf the CPU does not have reads as 0. The XSAVE state comes from
    /// <c>GetEnabledXStateFeatures</c> of kernel32, which reports the bits XGETBV(0) returns; the .NET
    /// <c>IsSupported</c> properties are not used because a setting such as <c>DOTNET_EnableAVX2=0</c> turns them off
    /// on a CPU that has the feature.
    /// </summary>
    public static CpuFeatureWords Read()
    {
        if (!IsX86Process)
        {
            return default;
        }

        var maxLeaf = (uint)X86Base.CpuId(0, 0).Eax;
        var maxExtLeaf = (uint)X86Base.CpuId(unchecked((int)0x80000000u), 0).Eax;
        var leaf1Ecx = maxLeaf >= 1 ? (uint)X86Base.CpuId(1, 0).Ecx : 0u;
        var leaf7Ebx = maxLeaf >= 7 ? (uint)X86Base.CpuId(7, 0).Ebx : 0u;
        var ext1Ecx = maxExtLeaf >= 0x80000001u ? (uint)X86Base.CpuId(unchecked((int)0x80000001u), 0).Ecx : 0u;
        var xcr0 = OperatingSystem.IsWindows() ? CpuFeatureNativeMethods.GetEnabledXStateFeatures() : 0UL;
        return new CpuFeatureWords(leaf1Ecx, leaf7Ebx, ext1Ecx, xcr0);
    }
}

internal static partial class CpuFeatureNativeMethods
{
    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial ulong GetEnabledXStateFeatures();
}
