namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// A non-negative integer in a <see cref="GpuWorkspace"/> with its exact bit length. The buffer holds at least
/// <see cref="Words"/> words; the words above the value are zero.
/// </summary>
/// <param name="Buffer">The owned buffer.</param>
/// <param name="Bits">The bit length of the value.</param>
internal readonly record struct DeviceHalfGcdNumber(GpuBigUInt Buffer, long Bits)
{
    /// <summary>The words that hold the value, at least one.</summary>
    public int Words => (int)Math.Max(1, (Bits + 31) / 32);

    /// <summary>The value as a view of exactly <see cref="Words"/> words.</summary>
    public GpuBigUIntView View => ((GpuBigUIntView)Buffer).Slice(0, Words);
}
