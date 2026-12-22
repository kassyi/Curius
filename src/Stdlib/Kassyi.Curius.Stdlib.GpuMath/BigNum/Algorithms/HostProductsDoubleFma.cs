using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The double FMA route of <see cref="HostProducts"/>: 52-bit limbs held in <see cref="double"/>, multiplied with fused
/// multiply-add (the trick of FLINT's <c>fft_small</c>), in blocks of 32 columns. Needs AVX-512 F.
/// </summary>
/// <remarks>
/// For limbs <c>x, y &lt; 2^52</c>, <c>p = fma(x, y, 2^104)</c> is <c>2^104 + x * y</c> rounded to a multiple of
/// <c>2^52</c>, so <c>h = p - 2^104</c> is exact and <c>l = fma(x, y, -h)</c> is the exact remainder, with
/// <c>|l| &lt;= 2^51</c>: <c>x * y = h + l</c>. The mantissa bits of <c>p</c> hold <c>h / 2^52</c> and those of
/// <c>l + 1.5 * 2^52</c> hold <c>l</c>, so both are summed as 64-bit integers and the constant parts are removed by
/// the count of terms. The two sums of a column are signed; the carry pass reads them as such.
/// </remarks>
internal static unsafe class HostProductsDoubleFma
{
    private const ulong Mask52 = (1UL << 52) - 1;

    // 2^104: a 52-bit by 52-bit product rounds to a multiple of 2^52 beside it
    private const double TwoPow104 = 20282409603651670423947251286016.0;

    // 1.5 * 2^52: adding it to an integer of at most 2^51 in magnitude leaves that integer in the low mantissa bits
    private const double ConversionBase = 6755399441055744.0;

    private const long TwoPow104Bits = 0x4670000000000000;
    private const long ConversionBaseBits = 0x4338000000000000;

    // A column sums at most min(ma, mb) terms; the 64-bit sums of h / 2^52 (below 2^52 each) must stay below 2^63
    private const long MaxLimbsOfTheShorterOperand = 2047;

    /// <summary>
    /// Writes the low <paramref name="rn"/> words of <c>a * b</c> to <paramref name="r"/>, zero above the product, with
    /// <see cref="HostProducts.ScratchWords"/> words at <paramref name="scratch"/>.
    /// </summary>
    public static void Multiply(ulong* r, int rn, ulong* a, int an, ulong* b, int bn, ulong* scratch)
    {
        if (rn <= 0)
        {
            return;
        }

        if (an <= 0 || bn <= 0)
        {
            new Span<ulong>(r, rn).Clear();
            return;
        }

        var ma = HostProducts.LimbCount(an);
        var mb = HostProducts.LimbCount(bn);
        if (Math.Min(ma, mb) > MaxLimbsOfTheShorterOperand)
        {
            HostProductsScalar.Multiply(r, rn, a, an, b, bn);
            return;
        }

        MultiplyBlocks(r, rn, a, an, b, bn, scratch, ma, mb);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void MultiplyBlocks(
        ulong* r, int rn, ulong* a, int an, ulong* b, int bn, ulong* scratch, long ma, long mb)
    {
        var cmax = Math.Min(((long)rn * 64 + 51) / 52, ma + mb);
        var cmaxp = HostProducts.RoundUpToBlock(cmax);
        var limbsA = (double*)scratch;
        var limbsB = limbsA + ma + HostProducts.SidePadding;
        var low = (long*)(limbsB + mb + HostProducts.SidePadding);
        var high = low + cmaxp;
        ToLimbs(limbsA, a, an);
        ToLimbs(limbsB, b, bn);
        for (var k = 1; k <= HostProducts.SidePadding; k++)
        {
            limbsB[-k] = 0;
        }

        for (var k = 0; k < HostProducts.SidePadding; k++)
        {
            limbsB[mb + k] = 0;
        }

        var twoPow104 = Vector512.Create(TwoPow104);
        var conversionBase = Vector512.Create(ConversionBase);
        for (long k = 0; k < cmaxp; k += 32)
        {
            var l0 = Vector512<long>.Zero;
            var l1 = l0;
            var l2 = l0;
            var l3 = l0;
            var h0 = l0;
            var h1 = l0;
            var h2 = l0;
            var h3 = l0;
            var i0 = Math.Max(0, k - (mb - 1));
            var i1 = Math.Min(ma - 1, k + 31);
            var count = i1 - i0 + 1;
            for (var i = i0; i <= i1; i++)
            {
                var ai = Vector512.Create(limbsA[i]);
                var bp = limbsB + k - i;
                Step(ai, Vector512.Load(bp), twoPow104, conversionBase, ref l0, ref h0);
                Step(ai, Vector512.Load(bp + 8), twoPow104, conversionBase, ref l1, ref h1);
                Step(ai, Vector512.Load(bp + 16), twoPow104, conversionBase, ref l2, ref h2);
                Step(ai, Vector512.Load(bp + 24), twoPow104, conversionBase, ref l3, ref h3);
            }

            if (count > 0)
            {
                // The sums carry count copies of the constant bits; the multiplication wraps, as the sums did
                var highBits = Vector512.Create(unchecked(TwoPow104Bits * count));
                var lowBits = Vector512.Create(unchecked(ConversionBaseBits * count));
                (l0 - lowBits).Store(low + k);
                (l1 - lowBits).Store(low + k + 8);
                (l2 - lowBits).Store(low + k + 16);
                (l3 - lowBits).Store(low + k + 24);
                (h0 - highBits).Store(high + k);
                (h1 - highBits).Store(high + k + 8);
                (h2 - highBits).Store(high + k + 16);
                (h3 - highBits).Store(high + k + 24);
            }
            else
            {
                new Span<long>(low + k, 32).Clear();
                new Span<long>(high + k, 32).Clear();
            }
        }

        // Limb c = low sum c + high sum (c - 1) + the carry before, signed, in base 2^52
        new Span<ulong>(r, rn).Clear();
        Int128 carry = 0;
        for (long c = 0; c < cmax; c++)
        {
            var v = (Int128)low[c] + (c > 0 ? high[c - 1] : 0) + carry;
            var limb = (ulong)v & Mask52;
            carry = v >> 52;
            var bit = 52 * c;
            var w = bit >> 6;
            var o = (int)(bit & 63);
            if (w < rn)
            {
                r[w] |= limb << o;
            }

            if (o > 12 && w + 1 < rn)
            {
                r[w + 1] |= limb >> (64 - o);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Step(
        Vector512<double> x,
        Vector512<double> y,
        Vector512<double> twoPow104,
        Vector512<double> conversionBase,
        ref Vector512<long> lowSum,
        ref Vector512<long> highSum)
    {
        var p = Avx512F.FusedMultiplyAdd(x, y, twoPow104);
        var h = p - twoPow104;
        var l = Avx512F.FusedMultiplyAdd(x, y, -h);
        highSum += p.AsInt64();
        lowSum += (l + conversionBase).AsInt64();
    }

    private static void ToLimbs(double* limbs, ulong* words, int count)
    {
        var m = HostProducts.LimbCount(count);
        for (long k = 0; k < m; k++)
        {
            var bit = 52 * k;
            var w = bit >> 6;
            var o = (int)(bit & 63);
            var v = words[w] >> o;
            if (o > 12 && w + 1 < count)
            {
                v |= words[w + 1] << (64 - o);
            }

            limbs[k] = v & Mask52;
        }
    }
}
