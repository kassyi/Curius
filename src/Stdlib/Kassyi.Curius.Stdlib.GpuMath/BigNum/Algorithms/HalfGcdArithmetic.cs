namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The operations <see cref="HalfGcd"/> needs on non-negative integers of one representation. Every operation returns
/// a new value that the caller owns and gives back with <see cref="Release"/>; the operands are only read. No result is
/// ever truncated: a result that would be negative throws.
/// </summary>
/// <typeparam name="TNumber">The representation of a number.</typeparam>
internal interface IHalfGcdArithmetic<TNumber>
{
    /// <summary>Numbers of at most this many bits go to <see cref="BaseHgcd"/>.</summary>
    long BaseBits { get; }

    /// <summary>
    /// The products of one node (4 of applying a half-gcd, 8 of multiplying two matrices) are independent: when an
    /// operand has at least this many bits, <see cref="HalfGcd"/> runs them in parallel. <see cref="long.MaxValue"/>
    /// runs them one after the other.
    /// </summary>
    long ParallelProductBits { get; }

    /// <summary>The bit length of <paramref name="x"/> (0 for zero).</summary>
    long BitLength(TNumber x);

    /// <summary>The sign of <c>x - y</c>.</summary>
    int Compare(TNumber x, TNumber y);

    /// <summary>A new value of <paramref name="value"/>.</summary>
    TNumber FromSmall(uint value);

    /// <summary>A new value equal to <paramref name="x"/>.</summary>
    TNumber Copy(TNumber x);

    /// <summary><c>x + y</c>.</summary>
    TNumber Add(TNumber x, TNumber y);

    /// <summary><c>x - y</c>; throws when <c>y &gt; x</c> (on the GPU, at the next read of the workspace).</summary>
    TNumber Subtract(TNumber x, TNumber y);

    /// <summary><c>x * y</c>.</summary>
    TNumber Multiply(TNumber x, TNumber y);

    /// <summary><c>x * 2^bits</c>.</summary>
    TNumber ShiftLeft(TNumber x, long bits);

    /// <summary><c>floor(x / 2^bits)</c>.</summary>
    TNumber ShiftRight(TNumber x, long bits);

    /// <summary><c>x mod 2^bits</c>.</summary>
    TNumber Low(TNumber x, long bits);

    /// <summary><c>floor(x / y)</c> and <c>x mod y</c>, for <c>y &gt; 0</c>.</summary>
    (TNumber Quotient, TNumber Remainder) DivRem(TNumber x, TNumber y);

    /// <summary>
    /// The half-gcd of <c>(a, b)</c>, both of at most <see cref="BaseBits"/> bits, by any exact method.
    /// </summary>
    HalfGcdResult<TNumber> BaseHgcd(TNumber a, TNumber b, HalfGcdStatistics? statistics);

    /// <summary>Gives back a value this arithmetic returned.</summary>
    void Release(TNumber x);
}

/// <summary>
/// The result <c>(alpha, beta, M)</c> of one half-gcd: <c>(A; B) = M (alpha; beta)</c> with
/// <c>M = (M00, M01; M10, M11)</c>, <c>M &gt;= 0</c> and <c>det M = 1</c>.
/// </summary>
/// <typeparam name="TNumber">The representation of a number.</typeparam>
internal readonly record struct HalfGcdResult<TNumber>(
    TNumber Alpha, TNumber Beta, TNumber M00, TNumber M01, TNumber M10, TNumber M11);

/// <summary>Counters of one half-gcd run, read by the tests (Lemma 7 and 8 of Moeller's paper).</summary>
internal sealed class HalfGcdStatistics
{
    /// <summary>The number of calls of hgcd-d, base cases included.</summary>
    public long Calls { get; set; }

    /// <summary>The most iterations one run of the loop of line 9 took.</summary>
    public int FirstLoopMax { get; set; }

    /// <summary>The most iterations one run of the loop of line 20 took.</summary>
    public int SecondLoopMax { get; set; }

    /// <summary>The number of matrices the outer gcd applied (each one certified).</summary>
    public int CertifiedMatrices { get; set; }

    /// <summary>The number of plain division steps of the outer gcd.</summary>
    public int OuterDivisionSteps { get; set; }
}

/// <summary>
/// <see cref="BigInteger"/> arithmetic on the host. Base cases of at most 127 bits run in <see cref="UInt128"/>.
/// </summary>
/// <param name="baseBits">The size at or below which <see cref="BaseHgcd"/> runs, at most 127.</param>
internal readonly struct HostHalfGcdArithmetic(long baseBits) : IHalfGcdArithmetic<BigInteger>
{
    /// <summary>The largest base size: the base case runs in <see cref="UInt128"/>.</summary>
    public const int MaxBaseBits = 127;

    /// <inheritdoc/>
    public long BaseBits { get; } = baseBits is >= 2 and <= MaxBaseBits
        ? baseBits
        : throw new ArgumentOutOfRangeException(nameof(baseBits), baseBits,
            $"The base size is 2 to {MaxBaseBits} bits.");

    /// <summary>
    /// The size from which the products of a node run in parallel: below it a product costs less than the tasks.
    /// </summary>
    public const long HostParallelProductBits = 4096;

    /// <inheritdoc/>
    public long ParallelProductBits => HostParallelProductBits;

    /// <inheritdoc/>
    public long BitLength(BigInteger x) => x.GetBitLength();

    /// <inheritdoc/>
    public int Compare(BigInteger x, BigInteger y) => x.CompareTo(y);

    /// <inheritdoc/>
    public BigInteger FromSmall(uint value) => value;

    /// <inheritdoc/>
    public BigInteger Copy(BigInteger x) => x;

    /// <inheritdoc/>
    public BigInteger Add(BigInteger x, BigInteger y) => x + y;

    /// <inheritdoc/>
    public BigInteger Subtract(BigInteger x, BigInteger y)
    {
        var difference = x - y;
        return difference.Sign >= 0
            ? difference
            : throw new InvalidOperationException(
                "A half-gcd subtraction went below zero: an internal invariant is broken.");
    }

    /// <inheritdoc/>
    public BigInteger Multiply(BigInteger x, BigInteger y) => x * y;

    /// <inheritdoc/>
    public BigInteger ShiftLeft(BigInteger x, long bits) => x << checked((int)bits);

    /// <inheritdoc/>
    public BigInteger ShiftRight(BigInteger x, long bits) => x >> checked((int)bits);

    /// <inheritdoc/>
    public BigInteger Low(BigInteger x, long bits) => x & ((BigInteger.One << checked((int)bits)) - 1);

    /// <inheritdoc/>
    public (BigInteger Quotient, BigInteger Remainder) DivRem(BigInteger x, BigInteger y) => BigInteger.DivRem(x, y);

    /// <inheritdoc/>
    public HalfGcdResult<BigInteger> BaseHgcd(BigInteger a, BigInteger b, HalfGcdStatistics? statistics)
    {
        var r = SmallHalfGcd.Run((UInt128)a, (UInt128)b);
        return new HalfGcdResult<BigInteger>(r.Alpha, r.Beta, r.M00, r.M01, r.M10, r.M11);
    }

    /// <inheritdoc/>
    public void Release(BigInteger x)
    {
    }
}

/// <summary>
/// The definition of the half-gcd (Moeller, section 5.1: repeated <c>sdiv</c> until <c>#(a - b) &lt;= s</c>) in
/// <see cref="UInt128"/>, for inputs of at most 127 bits; the matrix entries are at most the inputs.
/// </summary>
internal static class SmallHalfGcd
{
    /// <summary>The half-gcd of <c>(a, b)</c> with <c>s = floor(#(a, b) / 2) + 1</c>.</summary>
    public static HalfGcdResult<UInt128> Run(UInt128 a, UInt128 b)
    {
        var n = Math.Max(BitLength(a), BitLength(b));
        if (n > HostHalfGcdArithmetic.MaxBaseBits)
        {
            throw new ArgumentOutOfRangeException(nameof(a), n, "The small half-gcd takes at most 127 bits.");
        }

        var s = n / 2 + 1;
        UInt128 m00 = 1, m01 = 0, m10 = 0, m11 = 1;
        while (BitLength(a > b ? a - b : b - a) > s)
        {
            if (a > b)
            {
                var q = Sdiv(a, b, s, out a);
                m01 += m00 * q;
                m11 += m10 * q;
            }
            else
            {
                var q = Sdiv(b, a, s, out b);
                m00 += m01 * q;
                m10 += m11 * q;
            }
        }

        return new HalfGcdResult<UInt128>(a, b, m00, m01, m10, m11);
    }

    // The largest q with q y < x and #(x - q y) > s (Moeller, section 5); x > y and #y > s.
    private static UInt128 Sdiv(UInt128 x, UInt128 y, int s, out UInt128 remainder)
    {
        var q = x / y;
        remainder = x - q * y;
        if (BitLength(remainder) <= s)
        {
            q--;
            remainder += y;
        }

        return q;
    }

    /// <summary>The bit length of <paramref name="x"/>.</summary>
    public static int BitLength(UInt128 x) => 128 - (int)UInt128.LeadingZeroCount(x);
}
