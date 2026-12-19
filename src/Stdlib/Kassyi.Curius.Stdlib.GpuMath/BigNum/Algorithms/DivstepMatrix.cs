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
    /// <summary>The most divsteps one call of <see cref="Run"/> takes, the bits of one limb.</summary>
    public const int MaxSteps = 62;

    /// <summary>
    /// The largest <c>|delta|</c> <see cref="Run"/> takes: the <c>2^62</c> a leaf accepts, plus <c>2^32</c> for the
    /// steps of the runs one leaf chains (each step moves <c>delta</c> by at most 1, and a leaf takes fewer than
    /// <c>2^32</c> steps), with room left below <c>2^63</c>.
    /// </summary>
    public const long MaxDelta = (1L << 62) + (1L << 32);

    /// <summary>
    /// Runs <paramref name="steps"/> divsteps (1 to <see cref="MaxSteps"/>) on the low words of <c>f</c> and <c>g</c>,
    /// in variable time.
    /// </summary>
    /// <returns>The <c>delta</c> after the steps.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="steps"/> is not in <c>[1, 62]</c>, or
    /// <c>|delta|</c> is above <see cref="MaxDelta"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="f"/> is even.</exception>
    /// <remarks>
    /// After libsecp256k1's <c>secp256k1_modinv64_divsteps_62_var</c>, with <c>eta = -delta</c>. With <c>i</c> steps
    /// left, <c>f 2^(steps - i) = mu f0 + mv g0</c> and <c>g 2^(steps - i) = mq f0 + mr g0</c>.
    /// </remarks>
    public static long Run(long delta, ulong f, ulong g, int steps, out DivstepMatrix matrix)
    {
        // With 63 steps an entry can reach 2^63, which a long does not hold. From 64 on the loop below never ends: i is
        // a shift count, taken mod 64, so at i = 64 no zero is counted and i stays where it is
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(steps, MaxSteps);

        // Near 2^63, eta = -delta and eta + 1 below wrap, and a wrong matrix comes back without an error
        if (delta is < -MaxDelta or > MaxDelta)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "|delta| must not exceed 2^62 + 2^32.");
        }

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
