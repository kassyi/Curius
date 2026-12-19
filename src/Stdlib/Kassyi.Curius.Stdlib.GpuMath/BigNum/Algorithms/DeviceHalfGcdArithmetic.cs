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

/// <summary>
/// <see cref="GpuBigUInt"/> arithmetic in one <see cref="GpuWorkspace"/> (the GPU, or the CPU fallback provider).
/// Every result is written into a buffer sized from the exact bit lengths of the operands, and its bit length is read
/// back once. Inputs of at most <see cref="BaseBits"/> bits go to the host arithmetic.
/// </summary>
/// <param name="workspace">The workspace the numbers live in.</param>
/// <param name="baseBits">The size at or below which the half-gcd runs on the host.</param>
/// <param name="host">The host arithmetic for the base cases.</param>
/// <param name="poolLimitWords">When the freed buffers the workspace pool keeps exceed this many words, a release
/// frees them. The pool keeps buffers per exact size and the operations take ever different sizes, so without the
/// limit it grows to gigabytes at <c>N</c> of 4 million words.</param>
internal readonly struct DeviceHalfGcdArithmetic(GpuWorkspace workspace, long baseBits, HostHalfGcdArithmetic host,
    long poolLimitWords) : IHalfGcdArithmetic<DeviceHalfGcdNumber>
{
    /// <inheritdoc/>
    public long BaseBits { get; } = baseBits >= host.BaseBits
        ? baseBits
        : throw new ArgumentOutOfRangeException(nameof(baseBits), baseBits, "The device base is below the host base.");

    /// <summary>A new number from a host value.</summary>
    public DeviceHalfGcdNumber FromBigInteger(BigInteger value)
    {
        var buffer = GpuBigUInt.FromBigInteger(workspace, value, 1);
        return new DeviceHalfGcdNumber(buffer, value.GetBitLength());
    }

    /// <summary>The host value of <paramref name="x"/>.</summary>
    public static BigInteger ToBigInteger(DeviceHalfGcdNumber x) => x.Buffer.ToBigInteger();

    // One workspace and one stream: the products queue behind each other
    /// <inheritdoc/>
    public long ParallelProductBits => long.MaxValue;

    /// <inheritdoc/>
    public long BitLength(DeviceHalfGcdNumber x) => x.Bits;

    /// <inheritdoc/>
    public int Compare(DeviceHalfGcdNumber x, DeviceHalfGcdNumber y) =>
        x.Bits != y.Bits ? x.Bits.CompareTo(y.Bits) : x.View.AsBorrowedBigUInt().CompareTo(y.View);

    /// <inheritdoc/>
    public DeviceHalfGcdNumber FromSmall(uint value) => FromBigInteger(value);

    /// <inheritdoc/>
    public DeviceHalfGcdNumber Copy(DeviceHalfGcdNumber x)
    {
        var copy = Rent(x.Words);
        copy.CopyFrom(x.View);
        return new DeviceHalfGcdNumber(copy, x.Bits);
    }

    /// <inheritdoc/>
    public DeviceHalfGcdNumber Add(DeviceHalfGcdNumber x, DeviceHalfGcdNumber y)
    {
        var result = Rent(Math.Max(x.Words, y.Words) + 1);
        return Finish(result, static (x, y, r) => GpuBigIntMath.Add(x.View, y.View, r), x, y);
    }

    /// <inheritdoc/>
    public DeviceHalfGcdNumber Subtract(DeviceHalfGcdNumber x, DeviceHalfGcdNumber y)
    {
        if (y.Bits > x.Bits)
        {
            throw new InvalidOperationException(
                "A half-gcd subtraction went below zero: an internal invariant is broken.");
        }

        // With equal bit lengths, Sub reports a difference below zero as an OverflowException: on the GPU at the next
        // read (the bit length read in Finish), on the CPU fallback at the call
        var result = Rent(x.Words);
        return Finish(result, static (x, y, r) => GpuBigIntMath.Sub(x.View, y.View, r), x, y);
    }

    /// <inheritdoc/>
    public DeviceHalfGcdNumber Multiply(DeviceHalfGcdNumber x, DeviceHalfGcdNumber y)
    {
        if (x.Bits == 0 || y.Bits == 0)
        {
            return FromSmall(0);
        }

        if (Math.Min(x.Bits, y.Bits) <= 32 && Math.Max(x.Bits, y.Bits) > 32)
        {
            return x.Bits <= 32 ? MultiplyByWord(x, y) : MultiplyByWord(y, x);
        }

        var result = Rent(x.Words + y.Words);
        return Finish(result, static (x, y, r) => GpuBigIntMath.Mul(x.View, y.View, r), x, y);
    }

    // The product of a value of at most 32 bits (not zero) and a longer one, as one pass over the longer one instead
    // of the general product
    private DeviceHalfGcdNumber MultiplyByWord(DeviceHalfGcdNumber word, DeviceHalfGcdNumber big)
    {
        var scalar = word.View.ToHostArray()[0];
        var result = Rent(big.Words + 1);
        try
        {
            GpuBigIntMath.Mul(big.View, scalar, result);
            return new DeviceHalfGcdNumber(result, result.GetBitLength());
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public DeviceHalfGcdNumber ShiftLeft(DeviceHalfGcdNumber x, long bits)
    {
        if (x.Bits == 0)
        {
            return FromSmall(0);
        }

        var shift = checked((int)bits);
        var result = Rent((int)((x.Bits + bits + 31) / 32));
        GpuBigIntMath.ShiftLeft(x.View, shift, result);
        return new DeviceHalfGcdNumber(result, x.Bits + bits);
    }

    /// <inheritdoc/>
    public DeviceHalfGcdNumber ShiftRight(DeviceHalfGcdNumber x, long bits)
    {
        if (bits >= x.Bits)
        {
            return FromSmall(0);
        }

        // ShiftRight takes a result as wide as the bits that remain of the whole operand width
        var shift = checked((int)bits);
        var result = Rent((int)Math.Max(1, (32L * x.Words - bits + 31) / 32));
        GpuBigIntMath.ShiftRight(x.View, shift, result);
        return new DeviceHalfGcdNumber(result, x.Bits - bits);
    }

    /// <inheritdoc/>
    public DeviceHalfGcdNumber Low(DeviceHalfGcdNumber x, long bits)
    {
        if (bits >= x.Bits)
        {
            return Copy(x);
        }

        if (bits == 0)
        {
            return FromSmall(0);
        }

        var words = (int)((bits + 31) / 32);
        var result = Rent(words);
        result.CopyFrom(x.View.Slice(0, words));
        var drop = (int)(32L * words - bits);
        if (drop > 0)
        {
            // Clears the bits at and above `bits` in the top word: the provider shifts in the width of the slice and
            // drops the bits shifted out, which here are exactly the bits to clear (GpuBigIntMath.ShiftLeft would
            // report them as an overflow). The slice, not the buffer: a rented buffer can be wider.
            var head = ((GpuBigUIntView)result).Slice(0, words).AsBorrowedBigUInt();
            workspace.Provider.ShiftLeft(workspace, head, drop, head);
            workspace.Provider.ShiftRight(workspace, head, drop, head);
        }

        return new DeviceHalfGcdNumber(result, result.GetBitLength());
    }

    /// <inheritdoc/>
    public (DeviceHalfGcdNumber Quotient, DeviceHalfGcdNumber Remainder) DivRem(DeviceHalfGcdNumber x,
        DeviceHalfGcdNumber y)
    {
        if (y.Bits == 0)
        {
            throw new DivideByZeroException("A half-gcd division by zero: an internal invariant is broken.");
        }

        if (x.Bits >= y.Bits && x.Bits - y.Bits <= MaxSmallQuotientBits && y.Bits > 64)
        {
            return SmallQuotientDivRem(x, y);
        }

        var quotient = Rent((int)Math.Max(1, (x.Bits - y.Bits + 1 + 31) / 32));
        GpuBigUInt remainder;
        try
        {
            remainder = Rent(y.Words);
        }
        catch
        {
            quotient.Dispose();
            throw;
        }

        try
        {
            GpuBigIntDivRem.DivRem(x.View, y.View, quotient, remainder);
            return (new DeviceHalfGcdNumber(quotient, quotient.GetBitLength()),
                new DeviceHalfGcdNumber(remainder, remainder.GetBitLength()));
        }
        catch
        {
            quotient.Dispose();
            remainder.Dispose();
            throw;
        }
    }

    // When the bit lengths of x and y differ by at most this much, the quotient fits a word (below 2^32) and the
    // general division is not needed
    private const int MaxSmallQuotientBits = 31;

    // x / y for 0 <= #x - #y <= 31 and #y > 64 without the general division. With k = #y - 64, xt = floor(x / 2^k) and
    // yt = floor(y / 2^k), q0 = floor(xt / (yt + 1)) is at most the quotient (yt + 1 > y / 2^k) and, as yt has 64
    // bits, at most one below it. So x - q0 y is the remainder or the remainder plus y. xt has at most 95 bits and
    // yt + 1 more than 63, so q0 is below 2^32. A result against either bound is a broken argument, not a case to
    // route elsewhere, and throws.
    private (DeviceHalfGcdNumber Quotient, DeviceHalfGcdNumber Remainder) SmallQuotientDivRem(DeviceHalfGcdNumber x,
        DeviceHalfGcdNumber y)
    {
        var k = y.Bits - 64;
        var yt = TopBits(y, k);
        var xt = TopBits(x, k);
        var q = (ulong)(xt / (yt + 1));
        if (q > uint.MaxValue)
        {
            throw new InvalidOperationException($"The estimated quotient {q} of a {x.Bits}-bit by {y.Bits}-bit " +
                "division does not fit a word.");
        }

        var product = Rent(y.Words + 1);
        GpuBigUInt remainderBuffer;
        try
        {
            GpuBigIntMath.Mul(y.View, (uint)q, product);
            remainderBuffer = Rent(x.Words);
        }
        catch
        {
            product.Dispose();
            throw;
        }

        try
        {
            // q0 y <= x, so the product has at most the words of x
            var productView = ((GpuBigUIntView)product).Slice(0, Math.Min(y.Words + 1, x.Words));
            GpuBigIntMath.Sub(x.View, productView, remainderBuffer);
        }
        catch
        {
            product.Dispose();
            remainderBuffer.Dispose();
            throw;
        }

        product.Dispose();
        var remainder = new DeviceHalfGcdNumber(remainderBuffer, remainderBuffer.GetBitLength());
        if (Compare(remainder, y) >= 0)
        {
            DeviceHalfGcdNumber corrected;
            try
            {
                corrected = Subtract(remainder, y);
            }
            catch
            {
                Release(remainder);
                throw;
            }

            Release(remainder);
            remainder = corrected;
            q++;
            if (Compare(remainder, y) >= 0)
            {
                Release(remainder);
                throw new InvalidOperationException($"The estimated quotient of a {x.Bits}-bit by {y.Bits}-bit " +
                    "division is more than one below the quotient.");
            }
        }

        try
        {
            return (FromBigInteger(q), remainder);
        }
        catch
        {
            Release(remainder);
            throw;
        }
    }

    // floor(v / 2^k) for a v of at most k + 96 bits, from the few top words only
    private static UInt128 TopBits(DeviceHalfGcdNumber v, long k)
    {
        var firstWord = (int)(k / 32);
        var words = v.View.Slice(firstWord, v.Words - firstWord).ToHostArray();
        var value = BigInteger.Zero;
        for (var i = words.Length - 1; i >= 0; i--)
        {
            value = (value << 32) | words[i];
        }

        return (UInt128)(value >> (int)(k % 32));
    }

    /// <inheritdoc/>
    public HalfGcdResult<DeviceHalfGcdNumber> BaseHgcd(DeviceHalfGcdNumber a, DeviceHalfGcdNumber b,
        HalfGcdStatistics? statistics)
    {
        var r = HalfGcd.Hgcd<BigInteger, HostHalfGcdArithmetic>(host, ToBigInteger(a), ToBigInteger(b), statistics);
        DeviceHalfGcdNumber alpha = default, beta = default, m00 = default, m01 = default, m10 = default;
        try
        {
            alpha = FromBigInteger(r.Alpha);
            beta = FromBigInteger(r.Beta);
            m00 = FromBigInteger(r.M00);
            m01 = FromBigInteger(r.M01);
            m10 = FromBigInteger(r.M10);
            return new HalfGcdResult<DeviceHalfGcdNumber>(alpha, beta, m00, m01, m10, FromBigInteger(r.M11));
        }
        catch
        {
            ReleaseIfSet(alpha);
            ReleaseIfSet(beta);
            ReleaseIfSet(m00);
            ReleaseIfSet(m01);
            ReleaseIfSet(m10);
            throw;
        }
    }

    /// <inheritdoc/>
    public void Release(DeviceHalfGcdNumber x)
    {
        x.Buffer.Dispose();
        if (workspace.PooledWords > poolLimitWords)
        {
            workspace.TrimMemoryPool();
        }
    }

    /// <summary>
    /// The pool limit for inputs of <paramref name="bits"/> bits: 16 times their words, at least 16 MiB.
    /// </summary>
    public static long PoolLimitWords(long bits) => Math.Max(1L << 22, 16 * ((bits + 31) / 32));

    private static void ReleaseIfSet(DeviceHalfGcdNumber x)
    {
        if (!x.Buffer.Handle.IsDefault)
        {
            x.Buffer.Dispose();
        }
    }

    // A zero buffer of at least `words` words. The pool of the workspace keeps freed buffers per exact size, and the
    // sizes of a half-gcd are all different, so a buffer is taken in one of four sizes per power of two (at most a
    // quarter wider than asked): freed buffers are taken again instead of piling up in the pool.
    private GpuBigUInt Rent(int words) => workspace.RentTemp(SizeClass(words));

    /// <summary>
    /// The smallest of <c>4, 5, 6, 7</c> times a power of two that is at least <paramref name="words"/>.
    /// </summary>
    internal static int SizeClass(int words)
    {
        if (words <= 8)
        {
            return words;
        }

        var step = 1 << (BitOperations.Log2((uint)words) - 2);
        return checked((words + step - 1) & -step);
    }

    // Runs an operation into result and reads the bit length back, which also reports a domain error of the operation;
    // the result is given back when either throws
    private static DeviceHalfGcdNumber Finish(GpuBigUInt result,
        Action<DeviceHalfGcdNumber, DeviceHalfGcdNumber, GpuBigUInt> operation, DeviceHalfGcdNumber x,
        DeviceHalfGcdNumber y)
    {
        try
        {
            operation(x, y, result);
            return new DeviceHalfGcdNumber(result, result.GetBitLength());
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}
