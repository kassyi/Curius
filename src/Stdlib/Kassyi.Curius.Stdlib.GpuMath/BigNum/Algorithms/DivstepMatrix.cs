namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The transition matrix <c>[[U, V], [Q, R]]</c> of <c>n</c> divsteps, at most 62:
/// <c>2^n (f_n; g_n) = [[U, V], [Q, R]] (f; g)</c>.
/// </summary>
/// <param name="U">The factor of <c>f</c> in the new <c>f</c>.</param>
/// <param name="V">The factor of <c>g</c> in the new <c>f</c>.</param>
/// <param name="Q">The factor of <c>f</c> in the new <c>g</c>.</param>
/// <param name="R">The factor of <c>g</c> in the new <c>g</c>.</param>
internal readonly record struct DivstepMatrix(long U, long V, long Q, long R)
{
    /// <summary>
    /// Runs <paramref name="steps"/> divsteps (1 to 62) on the low words of <c>f</c> and <c>g</c>, in variable time.
    /// </summary>
    /// <returns>The <c>delta</c> after the steps.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="f"/> is even.</exception>
    /// <remarks>
    /// After libsecp256k1's <c>secp256k1_modinv64_divsteps_62_var</c>, with <c>eta = -delta</c>. With <c>i</c> steps
    /// left, <c>f 2^(steps - i) = mu f0 + mv g0</c> and <c>g 2^(steps - i) = mq f0 + mr g0</c>.
    /// </remarks>
    public static long Run(long delta, ulong f, ulong g, int steps, out DivstepMatrix matrix)
    {
        // With f even, adding a multiple of f cannot clear the low bit of g, and the loop below would never end
        if ((f & 1) == 0)
        {
            throw new InvalidOperationException("The divstep state is corrupt: f is even.");
        }

        var eta = -delta;
        ulong mu = 1, mv = 0, mq = 0, mr = 1;
        var i = steps;
        while (true)
        {
            var zeros = BitOperations.TrailingZeroCount(g | (ulong.MaxValue << i));
            g >>= zeros;
            mu <<= zeros;
            mv <<= zeros;
            eta -= zeros;
            i -= zeros;
            if (i == 0)
            {
                break;
            }

            ulong w;
            if (eta < 0)
            {
                eta = -eta;
                (f, g) = (g, 0 - f);
                (mu, mq) = (mq, 0 - mu);
                (mv, mr) = (mr, 0 - mv);
                var limit = (int)Math.Min(eta + 1, i);
                var mask = (ulong.MaxValue >> (64 - limit)) & 63UL;
                w = (f * g * ((f * f) - 2)) & mask;
            }
            else
            {
                var limit = (int)Math.Min(eta + 1, i);
                var mask = (ulong.MaxValue >> (64 - limit)) & 15UL;
                w = f + (((f + 1) & 4) << 1);
                w = (0 - (w * g)) & mask;
            }

            g += f * w;
            mq += mu * w;
            mr += mv * w;
        }

        matrix = new DivstepMatrix((long)mu, (long)mv, (long)mq, (long)mr);
        return -eta;
    }
}
