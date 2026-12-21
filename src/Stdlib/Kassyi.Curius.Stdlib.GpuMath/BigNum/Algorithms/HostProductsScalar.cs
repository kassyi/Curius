namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>The scalar route of <see cref="HostProducts"/>: schoolbook multiplication on 64-bit words.</summary>
internal static unsafe class HostProductsScalar
{
    /// <summary>Writes the low <paramref name="rn"/> words of <c>a * b</c> to <paramref name="r"/>, zero above the
    /// product.</summary>
    public static void Multiply(ulong* r, int rn, ulong* a, int an, ulong* b, int bn)
    {
        new Span<ulong>(r, rn).Clear();
        for (var i = 0; i < an && i < rn; i++)
        {
            ulong carry = 0;
            var ai = a[i];
            for (var j = 0; j < bn && i + j < rn; j++)
            {
                // ai * b[j] + r[i + j] + carry is at most 2^128 - 1, so the high word of the sum never overflows
                var high = Math.BigMul(ai, b[j], out var low);
                var sum = low + r[i + j];
                var carryOut = sum < low ? 1UL : 0UL;
                sum += carry;
                carryOut += sum < carry ? 1UL : 0UL;
                r[i + j] = sum;
                carry = high + carryOut;
            }

            if (i + bn < rn)
            {
                // Nothing above row i wrote this word yet
                r[i + bn] = carry;
            }
        }
    }
}
