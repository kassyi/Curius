

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// Represents an arbitrary-precision unsigned floating-point number on the GPU using a dynamic-size significand and separate exponent.
/// </summary>
/// <remarks>
/// <para><b>Representation:</b> Value equals $\text{Significand} \times 2^{\text{Exponent}}$.</para>
/// <para><b>Performance:</b> Backed by device memory allocations in <see cref="GpuBigUInt"/> significand with zero heap overhead on the host.</para>
/// <para><b>Memory Management:</b> Implements <see cref="IDisposable"/> to release the GPU buffer allocated for <see cref="Significand"/>.</para>
/// <para><b>Thread Safety:</b> Value-type semantics; distinct instances are safe for concurrent read operations.</para>
/// <para><b>Equality:</b> <see cref="Equals(GpuBigUFloat)"/> and <see cref="GetHashCode"/> compare identity (the significand buffer and the exponent) and never
/// read device memory; <c>==</c>, <c>!=</c> and <see cref="CompareTo(GpuBigUFloat)"/> compare values on the GPU. The two differ on
/// purpose, as <c>==</c> and <see cref="double.Equals(double)"/> differ for <see cref="double.NaN"/>.</para>
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuBigUFloat : IGpuBigNumber<GpuBigUFloat>
{
    /// <summary>
    /// Gets the significand (mantissa) stored as a dynamic-size unsigned big integer in GPU device memory.
    /// </summary>
    public GpuBigUInt Significand
    {
        get;
    }

    /// <summary>
    /// Gets the binary base-2 exponent of the floating-point number.
    /// </summary>
    public int Exponent
    {
        get;
    }

    /// <inheritdoc/>
    public GpuWorkspace Workspace => Significand.Workspace;

    /// <inheritdoc/>
    public GpuBigUInt Magnitude => Significand;

    /// <inheritdoc/>
    public bool IsNegative => false;

    /// <inheritdoc/>
    public bool CanBeNegative => false;

    /// <inheritdoc/>
    public long EffectiveScale => (long)Exponent + Significand.GetBitLength();

    /// <inheritdoc/>
    public bool IsZero() => Significand.IsZero();

    /// <inheritdoc/>
    public int GetBitLength() => Significand.GetBitLength();

    /// <inheritdoc/>
    static bool IGpuBigNumber<GpuBigUFloat>.AdditionIsExact => false;

    /// <inheritdoc/>
    public static GpuBigUFloat Create([TakesOwnership] GpuBigUInt magnitude, int exponent, bool isNegative)
    {
        if (isNegative && !magnitude.IsZero())
        {
            throw new ArgumentOutOfRangeException(nameof(isNegative), "Unsigned number cannot be negative.");
        }

        return new GpuBigUFloat(magnitude, exponent);
    }

    /// <summary>
    /// Releases the GPU global device memory resources allocated for the underlying <see cref="Significand"/>.
    /// </summary>
    public void Dispose() => Significand.Dispose();

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuBigUFloat"/> struct with the specified significand and exponent.
    /// </summary>
    /// <param name="significand">The significand payload. Takes ownership of the GPU buffer.</param>
    /// <param name="exponent">The binary base-2 exponent.</param>
    public GpuBigUFloat([TakesOwnership] GpuBigUInt significand, int exponent)
    {
        Significand = significand;
        Exponent = exponent;
    }

    /// <summary>
    /// Creates a deferred expression representing the addition of two unsigned floating-point values.
    /// </summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>A binary expression node representing the addition.</returns>
    public static BinaryExpr<GpuBigUFloat, AddOp> operator +(GpuBigUFloat left, GpuBigUFloat right) =>
        new(left, right);

    /// <summary>
    /// Creates a deferred expression representing the subtraction of two unsigned floating-point values.
    /// </summary>
    /// <param name="left">The minuend operand.</param>
    /// <param name="right">The subtrahend operand.</param>
    /// <returns>A binary expression node representing the subtraction.</returns>
    /// <remarks>
    /// The expression is evaluated when it is converted to <see cref="GpuBigUFloat"/>. That evaluation throws
    /// <see cref="OverflowException"/> when <paramref name="right"/> is greater than <paramref name="left"/>: an unsigned
    /// value has no negative difference, as with a <see langword="checked"/> <see cref="uint"/> subtraction.
    /// </remarks>
    public static BinaryExpr<GpuBigUFloat, SubOp> operator -(GpuBigUFloat left, GpuBigUFloat right) =>
        new(left, right);

    /// <summary>
    /// Creates a deferred expression representing the multiplication of two unsigned floating-point values.
    /// </summary>
    /// <param name="left">The multiplicand operand.</param>
    /// <param name="right">The multiplier operand.</param>
    /// <returns>A binary expression node representing the multiplication.</returns>
    public static BinaryExpr<GpuBigUFloat, MulOp> operator *(GpuBigUFloat left, GpuBigUFloat right) =>
        new(left, right);

    /// <summary>
    /// Creates a deferred expression representing the division of two unsigned floating-point values.
    /// </summary>
    /// <param name="left">The dividend operand.</param>
    /// <param name="right">The divisor operand.</param>
    /// <returns>A binary expression node representing the division.</returns>
    public static BinaryExpr<GpuBigUFloat, DivOp> operator /(GpuBigUFloat left, GpuBigUFloat right) =>
        new(left, right);

    /// <summary>
    /// Normalizes the unsigned floating-point value by shifting significand bits and adjusting the exponent.
    /// </summary>
    /// <param name="leadingZeros">The number of leading zero bits in the significand.</param>
    /// <param name="carryOut"><see langword="true"/> if an arithmetic carry out occurred during addition; otherwise, <see langword="false"/>.</param>
    /// <returns>The normalized <see cref="GpuBigUFloat"/> instance.</returns>
    public GpuBigUFloat Normalize(int leadingZeros = 0, bool carryOut = false) =>
        CaptureGate.Run(Workspace, this, leadingZeros, carryOut,
            static (self, leadingZeros, carryOut) => self.NormalizeCore(leadingZeros, carryOut));

    private GpuBigUFloat NormalizeCore(int leadingZeros, bool carryOut)
    {
        if (Significand.IsZero() && !carryOut)
        {
            return new GpuBigUFloat(Significand, 0);
        }

        var normExp = Exponent;
        var normSig = Significand;

        // The significand keeps its width: the shift drops the low bit of a carry, or moves leading zeros out. An
        // expression shift would size the result by its bound instead.
        if (carryOut)
        {
            normSig = ShiftWithinWidth(normSig, -1);
            checked
            {
                normExp = Exponent + 1;
            }
        }
        else if (leadingZeros > 0)
        {
            normSig = ShiftWithinWidth(normSig, leadingZeros);
            checked
            {
                normExp = Exponent - leadingZeros;
            }
        }

        return new GpuBigUFloat(normSig, normExp);
    }

    // significand * 2^signedBitShift in a new buffer of the same width (a negative shift moves right)
    private static GpuBigUInt ShiftWithinWidth(GpuBigUInt significand, int signedBitShift)
    {
        var shifted = significand.Workspace.RentTemp(significand.NumWords);
        GpuBigIntMath.ShiftAndResize(significand, signedBitShift, shifted);
        return shifted;
    }

    /// <summary>
    /// Divides the unsigned floating-point number by a 32-bit unsigned integer scalar.
    /// </summary>
    /// <param name="divisor">The 32-bit unsigned integer divisor.</param>
    /// <returns>A tuple containing the quotient <see cref="GpuBigUFloat"/> and the 32-bit integer remainder.</returns>
    public (GpuBigUFloat Quotient, uint Remainder) DivideByUInt32(uint divisor) =>
        CaptureGate.Run(Workspace, this, divisor,
            static (self, divisor) => self.DivideByUInt32Core(divisor));

    private (GpuBigUFloat Quotient, uint Remainder) DivideByUInt32Core(uint divisor)
    {
        var (quotSig, remainder) = Significand.DivideByUInt32(divisor);
        return (new GpuBigUFloat(quotSig, Exponent), remainder);
    }

    /// <summary>
    /// Adds another <see cref="GpuBigUFloat"/> to this instance.
    /// </summary>
    /// <param name="other">The value to add.</param>
    /// <returns>The sum of this instance and <paramref name="other"/>.</returns>
    public GpuBigUFloat Add(GpuBigUFloat other) => this + other;

    /// <summary>
    /// Subtracts another <see cref="GpuBigUFloat"/> from this instance.
    /// </summary>
    /// <param name="other">The value to subtract.</param>
    /// <returns>The difference of this instance minus <paramref name="other"/>.</returns>
    /// <exception cref="OverflowException"><paramref name="other"/> is greater than this instance, so the difference
    /// is negative (as with a <see langword="checked"/> <see cref="uint"/> subtraction).</exception>
    public GpuBigUFloat Subtract(GpuBigUFloat other) => this - other;

    /// <summary>
    /// Multiplies this instance by another <see cref="GpuBigUFloat"/>.
    /// </summary>
    /// <param name="other">The multiplier value.</param>
    /// <returns>The product of this instance and <paramref name="other"/>.</returns>
    public GpuBigUFloat Multiply(GpuBigUFloat other) => this * other;

    /// <summary>
    /// Divides this instance by another <see cref="GpuBigUFloat"/>.
    /// </summary>
    /// <param name="other">The divisor value.</param>
    /// <returns>The quotient of this instance divided by <paramref name="other"/>.</returns>
    public GpuBigUFloat Divide(GpuBigUFloat other) => this / other;

    /// <summary>
    /// Compares this instance to another <see cref="GpuBigUFloat"/> and returns an integer indicating their relative order.
    /// </summary>
    /// <param name="other">The <see cref="GpuBigUFloat"/> to compare with this instance.</param>
    /// <returns>
    /// A signed integer that indicates the relative values of this instance and <paramref name="other"/>:
    /// Less than zero if this instance is less than <paramref name="other"/>,
    /// Zero if this instance equals <paramref name="other"/>,
    /// Greater than zero if this instance is greater than <paramref name="other"/>.
    /// </returns>
    public int CompareTo(GpuBigUFloat other) => GpuBigNumberAlgorithms.Compare(this, other);

    /// <summary>
    /// Indicates whether the current instance has the same significand buffer and exponent as another <see cref="GpuBigUFloat"/>.
    /// </summary>
    /// <param name="other">A <see cref="GpuBigUFloat"/> to compare with this instance.</param>
    /// <returns>
    /// <see langword="true"/> if <see cref="Significand"/> refers to the same buffer (<see cref="GpuBigUInt.Equals(GpuBigUInt)"/>) and <see cref="Exponent"/> is the same; otherwise, <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// Like the integer types, <see cref="Equals(GpuBigUFloat)"/> and <see cref="GetHashCode"/> compare identity, not values: two
    /// separate buffers holding the same value, or the same value written with another exponent (<c>12 * 2^0</c> and <c>3 * 2^2</c>), are not
    /// equal. Use <c>==</c> or <see cref="CompareTo(GpuBigUFloat)"/> to compare values on the GPU. Neither member reads device
    /// memory, so both also work on a disposed value.
    /// </remarks>
    public bool Equals(GpuBigUFloat other) => Significand.Equals(other.Significand) && Exponent == other.Exponent;

    /// <summary>
    /// Determines whether the specified object is equal to the current instance.
    /// </summary>
    /// <param name="obj">The object to compare with the current instance.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="GpuBigUFloat"/> and equals the current instance; otherwise, <see langword="false"/>.</returns>
    public override bool Equals(object? obj) => obj is GpuBigUFloat other && Equals(other);

    /// <summary>
    /// Returns the hash code of the significand buffer and the exponent, consistent with <see cref="Equals(GpuBigUFloat)"/>.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(Significand, Exponent);

    /// <summary>
    /// Determines whether two specified <see cref="GpuBigUFloat"/> instances have the same value on the GPU.
    /// </summary>
    /// <param name="left">The first value to compare.</param>
    /// <param name="right">The second value to compare.</param>
    /// <returns><see langword="true"/> if the values are equal; otherwise, <see langword="false"/>.</returns>
    public static bool operator ==(GpuBigUFloat left, GpuBigUFloat right) => left.CompareTo(right) == 0;

    /// <summary>
    /// Determines whether two specified <see cref="GpuBigUFloat"/> instances have different values on the GPU.
    /// </summary>
    /// <param name="left">The first value to compare.</param>
    /// <param name="right">The second value to compare.</param>
    /// <returns><see langword="true"/> if the values differ; otherwise, <see langword="false"/>.</returns>
    public static bool operator !=(GpuBigUFloat left, GpuBigUFloat right) => left.CompareTo(right) != 0;

    /// <summary>
    /// Determines whether one specified <see cref="GpuBigUFloat"/> is less than another specified <see cref="GpuBigUFloat"/>.
    /// </summary>
    /// <param name="left">The first value to compare.</param>
    /// <param name="right">The second value to compare.</param>
    /// <returns><see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>; otherwise, <see langword="false"/>.</returns>
    public static bool operator <(GpuBigUFloat left, GpuBigUFloat right) => left.CompareTo(right) < 0;

    /// <summary>
    /// Determines whether one specified <see cref="GpuBigUFloat"/> is greater than another specified <see cref="GpuBigUFloat"/>.
    /// </summary>
    /// <param name="left">The first value to compare.</param>
    /// <param name="right">The second value to compare.</param>
    /// <returns><see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>; otherwise, <see langword="false"/>.</returns>
    public static bool operator >(GpuBigUFloat left, GpuBigUFloat right) => left.CompareTo(right) > 0;

    /// <summary>
    /// Implicitly evaluates and converts an addition expression to an evaluated <see cref="GpuBigUFloat"/> instance.
    /// </summary>
    /// <param name="expr">The binary addition expression.</param>
    /// <returns>The evaluated <see cref="GpuBigUFloat"/> result.</returns>
    public static implicit operator GpuBigUFloat(BinaryExpr<GpuBigUFloat, AddOp> expr)
    {
        var visitor = new GpuBigFloatExpressionVisitor(expr.Left.Significand.Workspace);
        return expr.Evaluate(ref visitor);
    }

    /// <summary>
    /// Implicitly evaluates and converts a subtraction expression to an evaluated <see cref="GpuBigUFloat"/> instance.
    /// </summary>
    /// <param name="expr">The binary subtraction expression.</param>
    /// <returns>The evaluated <see cref="GpuBigUFloat"/> result.</returns>
    /// <exception cref="OverflowException">The subtrahend is greater than the minuend, so the difference is
    /// negative.</exception>
    public static implicit operator GpuBigUFloat(BinaryExpr<GpuBigUFloat, SubOp> expr)
    {
        var visitor = new GpuBigFloatExpressionVisitor(expr.Left.Significand.Workspace);
        return expr.Evaluate(ref visitor);
    }

    /// <summary>
    /// Implicitly evaluates and converts a multiplication expression to an evaluated <see cref="GpuBigUFloat"/> instance.
    /// </summary>
    /// <param name="expr">The binary multiplication expression.</param>
    /// <returns>The evaluated <see cref="GpuBigUFloat"/> result.</returns>
    public static implicit operator GpuBigUFloat(BinaryExpr<GpuBigUFloat, MulOp> expr)
    {
        var visitor = new GpuBigFloatExpressionVisitor(expr.Left.Significand.Workspace);
        return expr.Evaluate(ref visitor);
    }

    /// <summary>
    /// Implicitly evaluates and converts a division expression to an evaluated <see cref="GpuBigUFloat"/> instance.
    /// </summary>
    /// <param name="expr">The binary division expression.</param>
    /// <returns>The evaluated <see cref="GpuBigUFloat"/> result.</returns>
    public static implicit operator GpuBigUFloat(BinaryExpr<GpuBigUFloat, DivOp> expr)
    {
        var visitor = new GpuBigFloatExpressionVisitor(expr.Left.Significand.Workspace);
        return expr.Evaluate(ref visitor);
    }

    /// <summary>
    /// Determines whether one specified <see cref="GpuBigUFloat"/> is less than or equal to another specified <see cref="GpuBigUFloat"/>.
    /// </summary>
    /// <param name="left">The first value to compare.</param>
    /// <param name="right">The second value to compare.</param>
    /// <returns><see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>; otherwise, <see langword="false"/>.</returns>
    public static bool operator <=(GpuBigUFloat left, GpuBigUFloat right) => left.CompareTo(right) <= 0;

    /// <summary>
    /// Determines whether one specified <see cref="GpuBigUFloat"/> is greater than or equal to another specified <see cref="GpuBigUFloat"/>.
    /// </summary>
    /// <param name="left">The first value to compare.</param>
    /// <param name="right">The second value to compare.</param>
    /// <returns><see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>; otherwise, <see langword="false"/>.</returns>
    public static bool operator >=(GpuBigUFloat left, GpuBigUFloat right) => left.CompareTo(right) >= 0;

    /// <inheritdoc/>
    static GpuBigUFloat IGpuBigNumber<GpuBigUFloat>.operator +(GpuBigUFloat left, GpuBigUFloat right) =>
        left + right;

    /// <inheritdoc/>
    static GpuBigUFloat IGpuBigNumber<GpuBigUFloat>.operator -(GpuBigUFloat left, GpuBigUFloat right) =>
        left - right;

    /// <inheritdoc/>
    static GpuBigUFloat IGpuBigNumber<GpuBigUFloat>.operator *(GpuBigUFloat left, GpuBigUFloat right) =>
        left * right;

    /// <inheritdoc/>
    static GpuBigUFloat IGpuBigNumber<GpuBigUFloat>.operator /(GpuBigUFloat left, GpuBigUFloat right) =>
        left / right;
}
