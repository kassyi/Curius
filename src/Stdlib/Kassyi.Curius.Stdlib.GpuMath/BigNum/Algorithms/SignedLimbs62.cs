namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Conversions between 32-bit words and the 62-bit limbs of <see cref="HostDivstepLeaf"/>, each held in a
/// <see cref="long"/>.
/// </summary>
internal static class SignedLimbs62
{
    /// <summary>The low 62 bits of a limb.</summary>
    public const long Mask = (1L << 62) - 1;

    /// <summary>Gets the limbs that hold <paramref name="bits"/> bits, at least 1.</summary>
    public static int CountFor(int bits) => (bits - 1) / 62 + 1;

    /// <summary>
    /// Gets bits <c>[bit, bit + 32)</c> of the number whose limbs <c>[0, top)</c> are 62-bit digits and whose limb
    /// <paramref name="top"/> is signed.
    /// </summary>
    public static uint WordAt(long[] limbs, int top, int bit)
    {
        var limb = bit / 62;
        var offset = bit % 62;
        if (limb >= top)
        {
            return (uint)(limbs[top] >> Math.Min(62 * (limb - top) + offset, 63));
        }

        var low = (ulong)limbs[limb] >> offset;
        if (offset > 30)
        {
            var next = limb + 1;
            var high = next >= top ? (ulong)limbs[top] : (ulong)limbs[next];
            low |= high << (62 - offset);
        }

        return (uint)low;
    }

    /// <summary>
    /// Reads the low <c>62 * count</c> bits of little-endian 32-bit words as 62-bit limbs; words beyond the span are 0.
    /// </summary>
    public static void Read(ReadOnlySpan<uint> words, long[] limbs, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var bit = 62 * i;
            ulong value = 0;
            for (var k = 0; k < 3; k++)
            {
                var w = bit / 32 + k;
                var shift = 32 * w - bit;

                // A word that starts at bit 62 or above of the limb adds nothing (and a shift by 64 would wrap)
                if (w < words.Length && shift < 62)
                {
                    value |= shift >= 0 ? (ulong)words[w] << shift : (ulong)words[w] >> -shift;
                }
            }

            limbs[i] = (long)value & Mask;
        }
    }
}
