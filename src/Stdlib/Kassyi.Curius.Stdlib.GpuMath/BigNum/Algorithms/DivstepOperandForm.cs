using Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>How the device reads a row <c>f</c> or <c>g</c>.</summary>
internal enum DivstepOperandForm
{
    /// <summary>Two's complement.</summary>
    TwosComplement = DivstepTreeKernels.FormTwosComplement,

    /// <summary>A magnitude and a device sign word.</summary>
    SignMagnitude = DivstepTreeKernels.FormSignMagnitude,
}
