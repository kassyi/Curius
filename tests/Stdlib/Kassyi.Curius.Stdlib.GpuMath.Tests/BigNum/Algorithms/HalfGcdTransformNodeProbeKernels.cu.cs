using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

// Timing baseline kernels of the device divstep tree (#2846): the pointwise step of a 2 x 2 matrix product kept in the NTT
// transform domain. For one prime, every point k gets out_ij[k] = l_i0[k] r_0j[k] + l_i1[k] r_1j[k] (mod p).
[SkipSnapshotConsistency("Timing baseline of the device divstep tree")]
[ExcludeFromCodeCoverage]
public static partial class HalfGcdTransformNodeProbeKernels
{
    /// <summary>The four entries of L R at every point of one prime's transforms.</summary>
    [GpuKernel]
    public static void MatrixPointwiseKernel(uint[] o00, uint[] o01, uint[] o10, uint[] o11, uint[] l00, uint[] l01,
        uint[] l10, uint[] l11, uint[] r00, uint[] r01, uint[] r10, uint[] r11, int count, uint prime, ulong magic)
    {
        Gpu.GridStrideLoop(count, k =>
        {
            uint a00 = l00[k];
            uint a01 = l01[k];
            uint a10 = l10[k];
            uint a11 = l11[k];
            uint b00 = r00[k];
            uint b01 = r01[k];
            uint b10 = r10[k];
            uint b11 = r11[k];
            o00[k] = AddMod(NttPrimeArithmetic.ModMulBarrett(a00, b00, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a01, b10, prime, magic), prime);
            o01[k] = AddMod(NttPrimeArithmetic.ModMulBarrett(a00, b01, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a01, b11, prime, magic), prime);
            o10[k] = AddMod(NttPrimeArithmetic.ModMulBarrett(a10, b00, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a11, b10, prime, magic), prime);
            o11[k] = AddMod(NttPrimeArithmetic.ModMulBarrett(a10, b01, prime, magic),
                NttPrimeArithmetic.ModMulBarrett(a11, b11, prime, magic), prime);
        });
    }

    [GpuDeviceFunction]
    private static uint AddMod(uint x, uint y, uint prime)
    {
        ulong sum = (ulong)x + y;
        return (uint)(sum >= prime ? sum - prime : sum);
    }
}
