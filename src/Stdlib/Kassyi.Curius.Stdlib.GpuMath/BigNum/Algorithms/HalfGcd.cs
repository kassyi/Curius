namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The sizes at which <see cref="HalfGcd.GreatestCommonDivisor"/> changes method.
/// </summary>
/// <param name="FinishBits">At or below this size the gcd is finished by
/// <see cref="BigInteger.GreatestCommonDivisor"/>.</param>
/// <param name="DeviceBaseBits">Above this size the numbers live in a <see cref="GpuWorkspace"/>; a half-gcd of at most
/// this size runs on the host in <see cref="BigInteger"/>.</param>
/// <param name="HostBaseBits">A half-gcd of at most this size runs in <see cref="UInt128"/> (at most 127).</param>
internal readonly record struct HalfGcdOptions(long FinishBits, long DeviceBaseBits, long HostBaseBits)
{
    /// <summary>The sizes used outside the tests.</summary>
    public static HalfGcdOptions Default { get; } =
        new(FinishBits: 1L << 14, DeviceBaseBits: 1L << 19, HostBaseBits: 120);
}

/// <summary>
/// The subquadratic gcd: Moeller's half-gcd <c>hgcd-d</c> (N. Moeller, "On Schoenhage's algorithm and subquadratic
/// integer gcd computation", Math. Comp. 77 (2008) 589-607, Figure 6) inside the outer loop of GMP's <c>mpn_gcd</c>.
/// </summary>
/// <remarks>
/// <para>
/// Notation of the paper: <c>#x</c> is the bit length of <c>x</c>, <c>#(x, y)</c> the larger and <c>#_(x, y)</c> the
/// smaller of two. A half-gcd of <c>(A, B)</c> returns <c>(alpha, beta, M)</c> with <c>(A; B) = M (alpha; beta)</c>,
/// <c>M &gt;= 0</c>, <c>det M = 1</c>, <c>#_(alpha, beta) &gt; S</c> and <c>#(alpha - beta) &lt;= S</c> for
/// <c>S = floor(#(A, B) / 2) + 1</c>; these conditions determine the result (Lemma 10).
/// </para>
/// <para>
/// The gcd value does not depend on the recursion being right: of every matrix it applies, the outer loop checks
/// <c>det M = 1</c> and that it takes the result back to the input (<c>M (alpha; beta) = (topA; topB)</c>), and it
/// applies the matrix exactly, so <c>gcd(A, B) = gcd(alpha', beta')</c> by Lemma 3. A defect inside the recursion can
/// only cost time or throw. A throw leaves temporaries to the disposal of the workspace.
/// </para>
/// <para>
/// What the outer loop trusts instead of certifying: its own division step, and the primitives of
/// <see cref="IHalfGcdArithmetic{TNumber}"/> (multiplication, division, comparison, the shifts) that the two checks and
/// the application themselves are made of. The certificate covers the recursion, not the arithmetic under it.
/// </para>
/// </remarks>
internal static class HalfGcd
{
    /// <summary>
    /// <c>gcd(a, b)</c> of the magnitudes, equal to <see cref="BigInteger.GreatestCommonDivisor"/>.
    /// </summary>
    /// <param name="a">The first value.</param>
    /// <param name="b">The second value.</param>
    /// <param name="options">The sizes at which the method changes; <see cref="HalfGcdOptions.Default"/> outside
    /// tests.</param>
    /// <param name="statistics">Counters the tests read, or <see langword="null"/>.</param>
    /// <returns>The greatest common divisor.</returns>
    /// <exception cref="InvalidOperationException">An internal invariant is broken (a matrix with a determinant other
    /// than 1, a value whose bit length shows it below zero); no value is returned.</exception>
    /// <exception cref="OverflowException">A subtraction went below zero where the bit lengths are equal, reported by
    /// the device arithmetic on the GPU and on its CPU fallback alike; no value is returned.</exception>
    public static BigInteger GreatestCommonDivisor(BigInteger a, BigInteger b, HalfGcdOptions options,
        HalfGcdStatistics? statistics = null)
    {
        a = BigInteger.Abs(a);
        b = BigInteger.Abs(b);
        var bits = Math.Max(a.GetBitLength(), b.GetBitLength());
        if (a.IsZero || b.IsZero || bits <= options.FinishBits)
        {
            return BigInteger.GreatestCommonDivisor(a, b);
        }

        var host = new HostHalfGcdArithmetic(options.HostBaseBits);
        if (bits > options.DeviceBaseBits)
        {
            using var workspace = new GpuWorkspace(checked((int)(2 * ((bits + 31) / 32))));
            var device = new DeviceHalfGcdArithmetic(workspace, options.DeviceBaseBits, host,
                DeviceHalfGcdArithmetic.PoolLimitWords(bits));
            var deviceA = device.FromBigInteger(a);
            var deviceB = device.FromBigInteger(b);
            var (reducedA, reducedB) = Reduce<DeviceHalfGcdNumber, DeviceHalfGcdArithmetic>(device, deviceA, deviceB,
                options.DeviceBaseBits, statistics);
            device.Release(deviceA);
            device.Release(deviceB);
            a = DeviceHalfGcdArithmetic.ToBigInteger(reducedA);
            b = DeviceHalfGcdArithmetic.ToBigInteger(reducedB);
            device.Release(reducedA);
            device.Release(reducedB);
        }

        var (finalA, finalB) = Reduce<BigInteger, HostHalfGcdArithmetic>(host, a, b, options.FinishBits, statistics);
        return BigInteger.GreatestCommonDivisor(finalA, finalB);
    }

    /// <summary>
    /// Whether <paramref name="divisor"/> divides <paramref name="value"/>, in time below quadratic: above
    /// <see cref="HalfGcdOptions.DeviceBaseBits"/> by the Newton division of <see cref="GpuBigIntDivRem"/>.
    /// </summary>
    /// <param name="divisor">The divisor; zero divides nothing.</param>
    /// <param name="value">The non-negative value.</param>
    /// <param name="options">The sizes at which the method changes.</param>
    /// <returns><see langword="true"/> when <c>value mod divisor = 0</c>.</returns>
    public static bool Divides(BigInteger divisor, BigInteger value, HalfGcdOptions options)
    {
        if (divisor.Sign <= 0 || value.Sign < 0)
        {
            return false;
        }

        if (value.GetBitLength() <= options.DeviceBaseBits)
        {
            return (value % divisor).IsZero;
        }

        using var workspace = new GpuWorkspace(checked((int)(2 * ((value.GetBitLength() + 31) / 32))));
        var device = new DeviceHalfGcdArithmetic(workspace, options.DeviceBaseBits,
            new HostHalfGcdArithmetic(options.HostBaseBits),
            DeviceHalfGcdArithmetic.PoolLimitWords(value.GetBitLength()));
        var deviceValue = device.FromBigInteger(value);
        var deviceDivisor = device.FromBigInteger(divisor);
        var (quotient, remainder) = device.DivRem(deviceValue, deviceDivisor);
        var divides = remainder.Bits == 0;
        device.Release(quotient);
        device.Release(remainder);
        device.Release(deviceValue);
        device.Release(deviceDivisor);
        return divides;
    }

    /// <summary>
    /// The outer loop (GMP's <c>mpn_gcd</c>): replaces <c>(A, B)</c> by a pair with the same gcd until the larger has
    /// at most <paramref name="finishBits"/> bits or the smaller is zero. Each turn applies the certified half-gcd
    /// matrix of the top third (the bits above <c>p = 2n / 3</c>), or takes one division step when that half-gcd is not
    /// defined or did not shrink the pair.
    /// </summary>
    /// <returns>An owned pair with the gcd of the input.</returns>
    internal static (TNumber A, TNumber B) Reduce<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber a, TNumber b,
        long finishBits, HalfGcdStatistics? statistics)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var bigger = arithmetic.Copy(a);
        var smaller = arithmetic.Copy(b);
        Order(arithmetic, ref bigger, ref smaller);
        while (arithmetic.BitLength(smaller) > 0 && arithmetic.BitLength(bigger) > finishBits)
        {
            var n = arithmetic.BitLength(bigger);
            var p = 2 * n / 3;
            var topA = arithmetic.ShiftRight(bigger, p);
            var topB = arithmetic.ShiftRight(smaller, p);
            var topBits = arithmetic.BitLength(topA);
            if (arithmetic.BitLength(topB) > topBits / 2 + 1)
            {
                var half = Hgcd(arithmetic, topA, topB, statistics);
                var lowA = arithmetic.Low(bigger, p);
                var lowB = arithmetic.Low(smaller, p);
                var (c, d) = ApplyCertified(arithmetic, p, half, topA, topB, lowA, lowB, statistics);
                Release(arithmetic, half);
                arithmetic.Release(lowA);
                arithmetic.Release(lowB);
                Replace(arithmetic, ref bigger, c);
                Replace(arithmetic, ref smaller, d);
            }
            else
            {
                DivisionStep(arithmetic, ref bigger, ref smaller, statistics);
            }

            arithmetic.Release(topA);
            arithmetic.Release(topB);
            Order(arithmetic, ref bigger, ref smaller);
            if (arithmetic.BitLength(smaller) > 0 && arithmetic.BitLength(bigger) >= n)
            {
                // Termination does not rest on the half-gcd: a turn that did not shrink the pair adds a division step
                DivisionStep(arithmetic, ref bigger, ref smaller, statistics);
                Order(arithmetic, ref bigger, ref smaller);
            }
        }

        return (bigger, smaller);
    }

    /// <summary>
    /// Checks <c>det M = 1</c> and <c>M (alpha; beta) = (topA; topB)</c> exactly, then returns
    /// <c>2^p (alpha; beta) + M^-1 (lowA; lowB)</c>. With both checks and the exact application,
    /// <c>(A; B) = M (C; D)</c> for <c>A = 2^p topA + lowA</c>, so the pair keeps its gcd (Lemma 3).
    /// </summary>
    /// <exception cref="InvalidOperationException">The determinant is not 1, the matrix does not take
    /// <c>(alpha; beta)</c> back to <c>(topA; topB)</c>, or a value would be negative by its bit length.</exception>
    /// <exception cref="OverflowException">A device subtraction went below zero with equal bit lengths.</exception>
    internal static (TNumber C, TNumber D) ApplyCertified<TNumber, TArithmetic>(TArithmetic arithmetic, long p,
        HalfGcdResult<TNumber> half, TNumber topA, TNumber topB, TNumber lowA, TNumber lowB,
        HalfGcdStatistics? statistics)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var diagonal = arithmetic.Multiply(half.M00, half.M11);
        var antiDiagonal = arithmetic.Multiply(half.M01, half.M10);
        var one = arithmetic.FromSmall(1);
        var antiDiagonalPlusOne = arithmetic.Add(antiDiagonal, one);
        var isUnimodular = arithmetic.Compare(diagonal, antiDiagonalPlusOne) == 0;
        arithmetic.Release(diagonal);
        arithmetic.Release(antiDiagonal);
        arithmetic.Release(one);
        arithmetic.Release(antiDiagonalPlusOne);
        if (!isUnimodular)
        {
            throw new InvalidOperationException(
                "A half-gcd matrix does not have determinant 1: an internal invariant is broken, no gcd is returned.");
        }

        if (!TakesBack(arithmetic, half, topA, topB))
        {
            throw new InvalidOperationException(
                "A half-gcd matrix does not take its own result back to its input: an internal invariant is broken, " +
                "no gcd is returned.");
        }

        if (statistics is not null)
        {
            statistics.CertifiedMatrices++;
        }

        return ApplyInverse(arithmetic, p, half, lowA, lowB);
    }

    // Whether M (alpha; beta) = (topA; topB). det M = 1 alone does not certify the gcd: it says that M is invertible
    // over the integers, not that it undoes what the recursion did, so a wrong alpha or beta from a defect inside the
    // recursion would pass with a unimodular M and change the gcd of the pair, a wrong 1 included. The check costs four
    // products of about #topA / 2 bits per outer turn, against a half-gcd of #topA bits.
    private static bool TakesBack<TNumber, TArithmetic>(TArithmetic arithmetic, HalfGcdResult<TNumber> half,
        TNumber topA, TNumber topB)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var m00Alpha = arithmetic.Multiply(half.M00, half.Alpha);
        var m01Beta = arithmetic.Multiply(half.M01, half.Beta);
        var a = arithmetic.Add(m00Alpha, m01Beta);
        arithmetic.Release(m00Alpha);
        arithmetic.Release(m01Beta);
        var m10Alpha = arithmetic.Multiply(half.M10, half.Alpha);
        var m11Beta = arithmetic.Multiply(half.M11, half.Beta);
        var b = arithmetic.Add(m10Alpha, m11Beta);
        arithmetic.Release(m10Alpha);
        arithmetic.Release(m11Beta);
        var takesBack = arithmetic.Compare(a, topA) == 0 && arithmetic.Compare(b, topB) == 0;
        arithmetic.Release(a);
        arithmetic.Release(b);
        return takesBack;
    }

    /// <summary>
    /// <c>hgcd-d(A, B)</c> of Figure 6, with one exit added: an input that already meets the output conditions
    /// (<c>#(A - B) &lt;= S</c>) is the answer by Lemma 10. Figure 6 as printed recurses on almost the full size for
    /// such an input (line 15 gives <c>p2 = 3</c>), which takes time exponential in the size.
    /// </summary>
    /// <param name="arithmetic">The arithmetic of the numbers.</param>
    /// <param name="a">A, read only.</param>
    /// <param name="b">B, read only.</param>
    /// <param name="statistics">Counters, or <see langword="null"/>.</param>
    /// <returns>An owned result.</returns>
    /// <exception cref="ArgumentException">The precondition <c>#_(A, B) &gt; S</c> does not hold.</exception>
    internal static HalfGcdResult<TNumber> Hgcd<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber a, TNumber b,
        HalfGcdStatistics? statistics)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        if (statistics is not null)
        {
            statistics.Calls++;
        }

        // Line 1
        var n = Math.Max(arithmetic.BitLength(a), arithmetic.BitLength(b));
        var s = n / 2 + 1;
        if (Math.Min(arithmetic.BitLength(a), arithmetic.BitLength(b)) <= s)
        {
            throw new ArgumentException($"hgcd-d needs #_(A, B) > floor(#(A, B) / 2) + 1 = {s}.", nameof(b));
        }

        if (DifferenceBitLength(arithmetic, a, b) <= s)
        {
            return Identity(arithmetic, arithmetic.Copy(a), arithmetic.Copy(b));
        }

        if (n <= arithmetic.BaseBits)
        {
            return arithmetic.BaseHgcd(a, b, statistics);
        }

        var currentA = arithmetic.Copy(a);
        var currentB = arithmetic.Copy(b);
        HalfGcdResult<TNumber> state;
        if (MinBitLength(arithmetic, currentA, currentB) > 3 * n / 4 + 2)
        {
            // Lines 4 to 7
            var first = Recurse(arithmetic, currentA, currentB, n / 2, statistics);
            state = first;
        }
        else
        {
            // Line 8
            state = Identity(arithmetic, currentA, currentB);
        }

        // Line 9: at most 4 steps (Lemma 7)
        var steps = 0;
        while (MaxBitLength(arithmetic, state.Alpha, state.Beta) > 3 * n / 4 + 1 &&
               DifferenceBitLength(arithmetic, state.Alpha, state.Beta) > s)
        {
            state = Step(arithmetic, state, s);
            steps++;
        }

        if (statistics is not null)
        {
            statistics.FirstLoopMax = Math.Max(statistics.FirstLoopMax, steps);
        }

        // Line 12, with the exit: once #(A - B) <= S, the loop of line 20 takes no step and the state is the answer
        if (MinBitLength(arithmetic, state.Alpha, state.Beta) > s + 2 &&
            DifferenceBitLength(arithmetic, state.Alpha, state.Beta) > s)
        {
            // Lines 14 to 19
            var n2 = MaxBitLength(arithmetic, state.Alpha, state.Beta);
            if (n2 > 3 * n / 4 + 1)
            {
                throw new InvalidOperationException(
                    $"hgcd-d: #(A, B) = {n2} after line 9 exceeds floor(3N/4) + 1 for N = {n} (Lemma 7).");
            }

            // Recurse gives back state.Alpha and state.Beta; the product takes the values of the second call
            var second = Recurse(arithmetic, state.Alpha, state.Beta, 2 * s - n2 + 1, statistics);
            var product = MultiplyMatrices(arithmetic, state, second);
            ReleaseMatrix(arithmetic, state);
            ReleaseMatrix(arithmetic, second);
            state = product;
        }

        // Line 20: at most 4 steps (Lemma 7)
        steps = 0;
        while (DifferenceBitLength(arithmetic, state.Alpha, state.Beta) > s)
        {
            state = Step(arithmetic, state, s);
            steps++;
        }

        if (statistics is not null)
        {
            statistics.SecondLoopMax = Math.Max(statistics.SecondLoopMax, steps);
        }

        return state;
    }

    // Lines 5 to 7 (and 16 to 18): split (A, B) at p, take the half-gcd of the top, apply it to the whole. Returns
    // (C, D, M) of the top call, owned; currentA and currentB are given back.
    private static HalfGcdResult<TNumber> Recurse<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber currentA,
        TNumber currentB, long p, HalfGcdStatistics? statistics)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var topA = arithmetic.ShiftRight(currentA, p);
        var topB = arithmetic.ShiftRight(currentB, p);
        var lowA = arithmetic.Low(currentA, p);
        var lowB = arithmetic.Low(currentB, p);
        arithmetic.Release(currentA);
        arithmetic.Release(currentB);
        var half = Hgcd(arithmetic, topA, topB, statistics);
        arithmetic.Release(topA);
        arithmetic.Release(topB);
        var (c, d) = ApplyInverse(arithmetic, p, half, lowA, lowB);
        arithmetic.Release(lowA);
        arithmetic.Release(lowB);
        arithmetic.Release(half.Alpha);
        arithmetic.Release(half.Beta);
        return half with { Alpha = c, Beta = d };
    }

    // (C; D) = 2^p (alpha; beta) + M^-1 (lowA; lowB) with M^-1 = (m11, -m01; -m10, m00):
    // C = (2^p alpha + m11 lowA) - m01 lowB and D = (2^p beta + m00 lowB) - m10 lowA, both positive (Lemma 6). A
    // subtraction below zero throws.
    private static (TNumber C, TNumber D) ApplyInverse<TNumber, TArithmetic>(TArithmetic arithmetic, long p,
        HalfGcdResult<TNumber> half, TNumber lowA, TNumber lowB)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        TNumber c;
        TNumber d;
        if (Math.Max(arithmetic.BitLength(lowA), arithmetic.BitLength(half.M00)) >= arithmetic.ParallelProductBits)
        {
            var products = MultiplyInParallel(arithmetic, [half.M11, half.M01, half.M00, half.M10],
                [lowA, lowB, lowB, lowA]);
            c = CombineProducts(arithmetic, half.Alpha, p, products[0], products[1]);
            d = CombineProducts(arithmetic, half.Beta, p, products[2], products[3]);
        }
        else
        {
            c = Combine(arithmetic, half.Alpha, p, half.M11, lowA, half.M01, lowB);
            d = Combine(arithmetic, half.Beta, p, half.M00, lowB, half.M10, lowA);
        }

        if (arithmetic.BitLength(c) == 0 || arithmetic.BitLength(d) == 0)
        {
            throw new InvalidOperationException("hgcd-d: an applied value is zero, which Lemma 6 excludes.");
        }

        return (c, d);
    }

    // The products xs[i] ys[i], run in parallel
    private static TNumber[] MultiplyInParallel<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber[] xs,
        TNumber[] ys)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var products = new TNumber[xs.Length];
        Parallel.For(0, xs.Length, i => products[i] = arithmetic.Multiply(xs[i], ys[i]));
        return products;
    }

    // (2^p top + plus) - minus, consuming plus and minus
    private static TNumber CombineProducts<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber top, long p,
        TNumber plus, TNumber minus)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var shifted = arithmetic.ShiftLeft(top, p);
        var sum = arithmetic.Add(shifted, plus);
        arithmetic.Release(shifted);
        arithmetic.Release(plus);
        var result = arithmetic.Subtract(sum, minus);
        arithmetic.Release(sum);
        arithmetic.Release(minus);
        return result;
    }

    // (2^p top + plusFactor plusValue) - minusFactor minusValue
    private static TNumber Combine<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber top, long p,
        TNumber plusFactor, TNumber plusValue, TNumber minusFactor, TNumber minusValue)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var shifted = arithmetic.ShiftLeft(top, p);
        var plus = arithmetic.Multiply(plusFactor, plusValue);
        var sum = arithmetic.Add(shifted, plus);
        arithmetic.Release(shifted);
        arithmetic.Release(plus);
        var minus = arithmetic.Multiply(minusFactor, minusValue);
        var result = arithmetic.Subtract(sum, minus);
        arithmetic.Release(sum);
        arithmetic.Release(minus);
        return result;
    }

    // One sdiv step on the larger of (alpha, beta) (Figure 5, lines 4 to 10): with alpha > beta, alpha becomes the
    // remainder and M <- M (1, q; 0, 1); otherwise beta does and M <- M (1, 0; q, 1)
    private static HalfGcdResult<TNumber> Step<TNumber, TArithmetic>(TArithmetic arithmetic,
        HalfGcdResult<TNumber> state, long s)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        if (arithmetic.Compare(state.Alpha, state.Beta) > 0)
        {
            var (q, remainder) = Sdiv(arithmetic, state.Alpha, state.Beta, s);
            var m01 = AddProduct(arithmetic, state.M01, state.M00, q);
            var m11 = AddProduct(arithmetic, state.M11, state.M10, q);
            arithmetic.Release(q);
            arithmetic.Release(state.Alpha);
            arithmetic.Release(state.M01);
            arithmetic.Release(state.M11);
            return state with { Alpha = remainder, M01 = m01, M11 = m11 };
        }
        else
        {
            var (q, remainder) = Sdiv(arithmetic, state.Beta, state.Alpha, s);
            var m00 = AddProduct(arithmetic, state.M00, state.M01, q);
            var m10 = AddProduct(arithmetic, state.M10, state.M11, q);
            arithmetic.Release(q);
            arithmetic.Release(state.Beta);
            arithmetic.Release(state.M00);
            arithmetic.Release(state.M10);
            return state with { Beta = remainder, M00 = m00, M10 = m10 };
        }
    }

    // sdiv(x, y, s) for x > y, #y > s: the largest q with q y < x and #(x - q y) > s (section 5). The full quotient,
    // then one less when the remainder would have s bits or fewer.
    private static (TNumber Quotient, TNumber Remainder) Sdiv<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber x,
        TNumber y, long s)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var (q, remainder) = arithmetic.DivRem(x, y);
        if (arithmetic.BitLength(remainder) <= s)
        {
            var one = arithmetic.FromSmall(1);
            var smallerQ = arithmetic.Subtract(q, one);
            var largerRemainder = arithmetic.Add(remainder, y);
            arithmetic.Release(one);
            arithmetic.Release(q);
            arithmetic.Release(remainder);
            q = smallerQ;
            remainder = largerRemainder;
        }

        if (arithmetic.BitLength(q) == 0 || arithmetic.BitLength(remainder) <= s)
        {
            throw new InvalidOperationException(
                "sdiv: no quotient leaves more than s bits; an internal invariant is broken.");
        }

        return (q, remainder);
    }

    // value + factor q
    private static TNumber AddProduct<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber value, TNumber factor,
        TNumber q)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var product = arithmetic.Multiply(factor, q);
        var sum = arithmetic.Add(value, product);
        arithmetic.Release(product);
        return sum;
    }

    // M M' of the two states, with alpha and beta of the right one (moved, not copied)
    private static HalfGcdResult<TNumber> MultiplyMatrices<TNumber, TArithmetic>(TArithmetic arithmetic,
        HalfGcdResult<TNumber> left, HalfGcdResult<TNumber> right)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        if (Math.Max(arithmetic.BitLength(left.M00), arithmetic.BitLength(right.M00)) >= arithmetic.ParallelProductBits)
        {
            var products = MultiplyInParallel(arithmetic,
                [left.M00, left.M01, left.M00, left.M01, left.M10, left.M11, left.M10, left.M11],
                [right.M00, right.M10, right.M01, right.M11, right.M00, right.M10, right.M01, right.M11]);
            var sums = new TNumber[4];
            for (var i = 0; i < 4; i++)
            {
                sums[i] = arithmetic.Add(products[2 * i], products[2 * i + 1]);
                arithmetic.Release(products[2 * i]);
                arithmetic.Release(products[2 * i + 1]);
            }

            return new HalfGcdResult<TNumber>(right.Alpha, right.Beta, sums[0], sums[1], sums[2], sums[3]);
        }

        var m00 = DotProduct(arithmetic, left.M00, right.M00, left.M01, right.M10);
        var m01 = DotProduct(arithmetic, left.M00, right.M01, left.M01, right.M11);
        var m10 = DotProduct(arithmetic, left.M10, right.M00, left.M11, right.M10);
        var m11 = DotProduct(arithmetic, left.M10, right.M01, left.M11, right.M11);
        return new HalfGcdResult<TNumber>(right.Alpha, right.Beta, m00, m01, m10, m11);
    }

    // x0 y0 + x1 y1
    private static TNumber DotProduct<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber x0, TNumber y0, TNumber x1,
        TNumber y1)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var first = arithmetic.Multiply(x0, y0);
        var second = arithmetic.Multiply(x1, y1);
        var sum = arithmetic.Add(first, second);
        arithmetic.Release(first);
        arithmetic.Release(second);
        return sum;
    }

    // One exact division step of the outer loop: (A, B) <- (B, A mod B). Like a matrix, the step is checked before it
    // is taken: A = q B + r with r < B keeps the gcd and the pair shrinking, whatever the division did inside. It costs
    // one product of q and B, and runs a few times per gcd.
    private static void DivisionStep<TNumber, TArithmetic>(TArithmetic arithmetic, ref TNumber bigger,
        ref TNumber smaller, HalfGcdStatistics? statistics)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var (q, remainder) = arithmetic.DivRem(bigger, smaller);
        var product = arithmetic.Multiply(q, smaller);
        arithmetic.Release(q);
        var sum = arithmetic.Add(product, remainder);
        arithmetic.Release(product);
        var exact = arithmetic.Compare(sum, bigger) == 0 && arithmetic.Compare(remainder, smaller) < 0;
        arithmetic.Release(sum);
        if (!exact)
        {
            arithmetic.Release(remainder);
            throw new InvalidOperationException(
                "An outer division step did not give A = q B + r with r < B: an internal invariant is broken.");
        }

        arithmetic.Release(bigger);
        bigger = smaller;
        smaller = remainder;
        if (statistics is not null)
        {
            statistics.OuterDivisionSteps++;
        }
    }

    private static void Order<TNumber, TArithmetic>(TArithmetic arithmetic, ref TNumber bigger, ref TNumber smaller)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        if (arithmetic.Compare(bigger, smaller) < 0)
        {
            (bigger, smaller) = (smaller, bigger);
        }
    }

    private static void Replace<TNumber, TArithmetic>(TArithmetic arithmetic, ref TNumber target, TNumber value)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        arithmetic.Release(target);
        target = value;
    }

    private static HalfGcdResult<TNumber> Identity<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber alpha,
        TNumber beta)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber> =>
        new(alpha, beta, arithmetic.FromSmall(1), arithmetic.FromSmall(0), arithmetic.FromSmall(0),
            arithmetic.FromSmall(1));

    private static void Release<TNumber, TArithmetic>(TArithmetic arithmetic, HalfGcdResult<TNumber> result)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        arithmetic.Release(result.Alpha);
        arithmetic.Release(result.Beta);
        ReleaseMatrix(arithmetic, result);
    }

    private static void ReleaseMatrix<TNumber, TArithmetic>(TArithmetic arithmetic, HalfGcdResult<TNumber> result)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        arithmetic.Release(result.M00);
        arithmetic.Release(result.M01);
        arithmetic.Release(result.M10);
        arithmetic.Release(result.M11);
    }

    // #(x - y)
    private static long DifferenceBitLength<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber x, TNumber y)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber>
    {
        var difference = arithmetic.Compare(x, y) >= 0 ? arithmetic.Subtract(x, y) : arithmetic.Subtract(y, x);
        var bits = arithmetic.BitLength(difference);
        arithmetic.Release(difference);
        return bits;
    }

    private static long MinBitLength<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber x, TNumber y)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber> =>
        Math.Min(arithmetic.BitLength(x), arithmetic.BitLength(y));

    private static long MaxBitLength<TNumber, TArithmetic>(TArithmetic arithmetic, TNumber x, TNumber y)
        where TArithmetic : struct, IHalfGcdArithmetic<TNumber> =>
        Math.Max(arithmetic.BitLength(x), arithmetic.BitLength(y));
}
