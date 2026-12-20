namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The implementation that multiplies two unsigned integers of the host subtree of the divstep gcd. Every route returns
/// the same exact words; they differ in speed and in the CPU features they need.
/// </summary>
internal enum HostProductRoute
{
    /// <summary>The best route this machine has (<see cref="HostProducts.Available"/>).</summary>
    Auto = 0,

    /// <summary>
    /// The native library: AVX-512 IFMA on 52-bit limbs (<c>vpmadd52luq</c>, <c>vpmadd52huq</c>). Needs the library, its
    /// signature and ABI version, AVX-512 F and VL, and the IFMA feature bit.
    /// </summary>
    Ifma = 1,

    /// <summary>C# with AVX-512 double fused multiply-add on 52-bit limbs. Needs AVX-512 F.</summary>
    DoubleFma = 2,

    /// <summary>C# schoolbook with <see cref="Math.BigMul(ulong, ulong, out ulong)"/>. Runs everywhere.</summary>
    Scalar = 3
}
