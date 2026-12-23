namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

/// <summary>
/// The capacity of a vector expression and its number of elements when that is known on the host, read once when the
/// node over it is built: both are fixed by then, and a node that asked its input every time would recurse through
/// every level of an expression built in a loop.
/// </summary>
internal readonly struct VectorShape
{
    private readonly int _length;
    private readonly bool _lengthKnown;

    private VectorShape(int capacity, bool lengthKnown, int length)
    {
        Capacity = capacity;
        _lengthKnown = lengthKnown;
        _length = lengthKnown ? length : 0;
    }

    /// <summary>Gets the upper bound of the number of elements.</summary>
    public int Capacity { get; }

    /// <summary>
    /// Gets the number of elements, or throws when it is known only on the device (as
    /// <see cref="DeviceCounted.KnownLength(IGpuBigIntVectorExpression)"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The number is known only on the device.</exception>
    public int Length => _lengthKnown ? _length : throw new InvalidOperationException(DeviceCounted.LengthUnknown);

    /// <summary>The shape of an integer vector.</summary>
    public static VectorShape Of(IGpuBigIntVectorExpression vector) =>
        new(vector.Capacity, vector.TryGetLength(out var length), length);

    /// <summary>The shape of a floating-point vector.</summary>
    public static VectorShape Of(IGpuBigFloatVectorExpression vector) =>
        new(vector.Capacity, vector.TryGetLength(out var length), length);

    /// <summary>The shape of a flag vector.</summary>
    public static VectorShape Of(IGpuBoolVectorExpression vector) =>
        new(vector.Capacity, vector.TryGetLength(out var length), length);

    /// <summary>
    /// The shape of an element-wise node over two inputs: the capacity of the left one (the node checks that the
    /// capacities match); the number of elements is known on the host only when both inputs know it and it is the
    /// same, since either input may be filtered on the device.
    /// </summary>
    public static VectorShape Paired(VectorShape left, VectorShape right) =>
        new(left.Capacity, left._lengthKnown && right._lengthKnown && left._length == right._length, left._length);

    /// <summary>The message of a Zip whose inputs have different lengths.</summary>
    public const string ZipLengthsMessage = "Vector lengths must match for Zip operations.";

    /// <summary>
    /// Throws when the evaluated inputs of a Zip have different lengths: <see cref="ThrowIfLengthsDiffer"/> compared
    /// their capacities, but an input implemented outside GpuMath may return another length than it reports.
    /// </summary>
    /// <exception cref="ArgumentException">The lengths differ.</exception>
    public static void ThrowIfEvaluatedLengthsDiffer(int leftLength, int rightLength) =>
        ThrowIfLengthsDiffer(leftLength, rightLength, ZipLengthsMessage);

    /// <summary>
    /// Throws when the two inputs of an element-wise node have different capacities; called before either is evaluated,
    /// so that a rejected node evaluates nothing.
    /// </summary>
    /// <exception cref="ArgumentException">The capacities differ.</exception>
    public static void ThrowIfLengthsDiffer(int leftCapacity, int rightCapacity, string message)
    {
        if (leftCapacity != rightCapacity)
        {
            throw new ArgumentException(message);
        }
    }

    /// <summary>The shape after a <c>Where</c>: the same capacity; the number is known only on the device.</summary>
    public VectorShape Filtered() => new(Capacity, false, 0);

    /// <summary>Gets the number of elements when it is known on the host.</summary>
    /// <param name="length">The number of elements, or 0.</param>
    /// <returns><see langword="true"/> when the number is known on the host.</returns>
    public bool TryGetLength(out int length)
    {
        length = _length;
        return _lengthKnown;
    }
}
