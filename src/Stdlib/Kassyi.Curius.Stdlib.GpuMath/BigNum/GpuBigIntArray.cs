namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// Represents a contiguous array of arbitrary-precision signed integers stored in NVIDIA GPU global device memory.
/// </summary>
public readonly struct GpuBigIntArray : IDisposable, IEquatable<GpuBigIntArray>
{
    /// <summary>
    /// Gets the underlying contiguous array of absolute values.
    /// </summary>
    public GpuBigUIntArray Values { get; }

    /// <summary>
    /// Gets the underlying contiguous array of sign indicators (1 word per element, 0 = positive, 1 = negative).
    /// </summary>
    public GpuBigUIntArray Signs { get; }

    /// <summary>
    /// Gets the length of the array (number of elements).
    /// </summary>
    public int Length => Values.Length;

    /// <summary>
    /// Gets the number of 32-bit words per element.
    /// </summary>
    public int WordsPerElement => Values.WordsPerElement;

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuBigIntArray"/> struct allocating zero-filled GPU device memory.
    /// </summary>
    /// <remarks>
    /// Both <see cref="Values"/> and <see cref="Signs"/> are zero-filled. Vector operations, including the comparisons of
    /// <see cref="Expressions.GpuBigIntVectorLinqExtensions"/>, read the sign word of each element, so write
    /// <see cref="Signs"/> together with <see cref="Values"/> when filling the array.
    /// </remarks>
    /// <param name="workspace">The GPU workspace managing memory allocations.</param>
    /// <param name="length">The number of elements in the array.</param>
    /// <param name="wordsPerElement">The number of 32-bit words per element.</param>
    public GpuBigIntArray(GpuWorkspace workspace, int length, int wordsPerElement)
    {
        this = CaptureGate.Run(workspace, workspace, length, wordsPerElement, Allocate, "new GpuBigIntArray");
    }

    private static GpuBigIntArray Allocate(GpuWorkspace workspace, int length, int wordsPerElement)
    {
        var values = new GpuBigUIntArray(workspace, length, wordsPerElement);
        try
        {
            return new GpuBigIntArray(values, new GpuBigUIntArray(workspace, length, 1));
        }
        catch
        {
            values.Dispose();
            throw;
        }
    }

    internal GpuBigIntArray([TakesOwnership] GpuBigUIntArray values, [TakesOwnership] GpuBigUIntArray signs)
    {
        if (values.Length != signs.Length)
        {
            throw new ArgumentException("Values and Signs array lengths must match.");
        }

        Values = values;
        Signs = signs;
    }

    /// <summary>
    /// Gets a view of the specified element (for debugging, involves slow device-to-host read of the sign).
    /// </summary>
    /// <param name="index">The index of the element.</param>
    /// <returns>
    /// A borrowed view of the element's device memory and its sign. It lives only inside the calling method (a
    /// <see langword="ref struct"/>) and must not be used after this array is disposed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the array.</exception>
    public GpuBigIntView GetElement(int index) => ((GpuBigIntArrayView)this).GetElement(index);

    /// <summary>
    /// Returns the element at <paramref name="index"/> as a <see cref="GpuBigInt"/> that does not own the buffer, for the
    /// internal plumbing that needs the owned type; disposing it frees nothing.
    /// </summary>
    /// <param name="index">The index of the element.</param>
    /// <returns>A borrowed <see cref="GpuBigInt"/>.</returns>
    internal GpuBigInt BorrowElement(int index) => GetElement(index).AsBorrowed();

    /// <summary>
    /// Creates a zero-allocation sub-slice of this GPU array.
    /// </summary>
    /// <param name="elementOffset">The starting element index of the slice.</param>
    /// <param name="elementCount">The number of elements in the slice.</param>
    /// <returns>
    /// A borrowed view of the elements. It lives only inside the calling method (a <see langword="ref struct"/>) and must
    /// not be used after this array is disposed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The range is not inside the array.</exception>
    public GpuBigIntArrayView Slice(int elementOffset, int elementCount) =>
        ((GpuBigIntArrayView)this).Slice(elementOffset, elementCount);

    /// <summary>
    /// Returns a range of elements as a <see cref="GpuBigIntArray"/> that does not own the buffers, for the internal
    /// plumbing that needs the owned type; disposing it frees nothing.
    /// </summary>
    /// <param name="elementOffset">The starting element index.</param>
    /// <param name="elementCount">The number of elements.</param>
    /// <returns>A borrowed <see cref="GpuBigIntArray"/>.</returns>
    internal GpuBigIntArray BorrowSlice(int elementOffset, int elementCount) =>
        Slice(elementOffset, elementCount).AsBorrowed();

    /// <summary>
    /// Indicates whether the current instance refers to the same magnitude and sign array buffers and shape as another
    /// <see cref="GpuBigIntArray"/>.
    /// </summary>
    /// <param name="other">A <see cref="GpuBigIntArray"/> to compare with this instance.</param>
    /// <returns>
    /// <see langword="true"/> if both <see cref="Values"/> and <see cref="Signs"/> equal those of
    /// <paramref name="other"/> (<see cref="GpuBigUIntArray.Equals(GpuBigUIntArray)"/>); otherwise,
    /// <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// <see cref="Equals(GpuBigIntArray)"/> and <see cref="GetHashCode"/> compare buffer identity and array shape
    /// rather than element values, and never read device memory; both also work on <see langword="default"/> or
    /// disposed instances.
    /// </remarks>
    public bool Equals(GpuBigIntArray other) => Values.Equals(other.Values) && Signs.Equals(other.Signs);

    /// <summary>
    /// Determines whether the specified object is equal to the current instance.
    /// </summary>
    /// <param name="obj">The object to compare with the current instance.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="obj"/> is a <see cref="GpuBigIntArray"/> and equals the current
    /// instance; otherwise, <see langword="false"/>.
    /// </returns>
    public override bool Equals(object? obj) => obj is GpuBigIntArray other && Equals(other);

    /// <summary>
    /// Returns a hash code based on the magnitude and sign buffer identities and shapes, consistent with
    /// <see cref="Equals(GpuBigIntArray)"/>.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(Values, Signs);

    /// <summary>
    /// Releases the GPU global device memory resources allocated for the underlying buffers.
    /// </summary>
    public void Dispose()
    {
        Values.Dispose();
        Signs.Dispose();
    }
}
