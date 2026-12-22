using System.Runtime.Intrinsics.X86;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The features of the CPU that decide the product route, as the runtime reports them. A plain record, so that the
/// route selector can be tested with CPUs this machine is not.
/// </summary>
/// <param name="Avx512F">AVX-512 F is usable: the CPU has it and the operating system enables the ZMM state.</param>
/// <param name="Avx512Vl">AVX-512 VL is usable.</param>
/// <param name="Avx512Ifma">The CPUID feature bit of AVX-512 IFMA (leaf 7, EBX bit 21) is set.</param>
internal readonly record struct HostCpuRecord(bool Avx512F, bool Avx512Vl, bool Avx512Ifma)
{
    private const int IfmaBit = 1 << 21;

    /// <summary>Reads the features of the CPU this process runs on.</summary>
    public static HostCpuRecord Read()
    {
        // CpuFeatureWords is not used: it reads XCR0 on Windows only. The runtime reports Avx512F.IsSupported only
        // when the operating system enables the ZMM state, on Windows and on Linux.
        var ifma = X86Base.IsSupported && (X86Base.CpuId(7, 0).Ebx & IfmaBit) != 0;
        return new HostCpuRecord(
            System.Runtime.Intrinsics.X86.Avx512F.IsSupported,
            System.Runtime.Intrinsics.X86.Avx512F.VL.IsSupported,
            ifma);
    }
}
