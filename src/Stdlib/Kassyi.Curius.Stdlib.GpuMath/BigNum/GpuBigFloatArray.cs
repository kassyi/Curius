namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// Represents a contiguous array of arbitrary-precision signed floating-point numbers stored in NVIDIA GPU global device memory.
/// </summary>
public readonly struct GpuBigFloatArray : IDisposable, IEquatable<GpuBigFloatArray>
{
    /// <summary>
    /// Gets the underlying contiguous array of unsigned significand magnitudes.
    /// </summary>
    public GpuBigUIntArray Significands { get; }

    /// <summary>
    /// Gets the underlying contiguous array of base-2 exponents (1 32-bit word per element, stored as two's complement <see cref="int"/> bits).
    /// </summary>
    public GpuBigUIntArray Exponents { get; }

    /// <summary>
    /// Gets the underlying contiguous array of sign indicators (1 word per element, 0 = positive, 1 = negative).
    /// </summary>
    public GpuBigUIntArray Signs { get; }

    /// <summary>
    /// Gets the <see cref="GpuWorkspace"/> associated with this GPU array instance.
    /// </summary>
    public GpuWorkspace Workspace => Significands.Workspace;

    /// <summary>
    /// Gets the length of the array (number of elements).
    /// </summary>
    public int Length => Significands.Length;

    /// <summary>
    /// Gets the number of 32-bit significand words per element.
    /// </summary>
    public int WordsPerElement => Significands.WordsPerElement;

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuBigFloatArray"/> struct allocating zero-filled GPU device memory.
    /// </summary>
    /// <param name="workspace">The GPU workspace managing memory allocations.</param>
    /// <param name="length">The number of elements in the array.</param>
    /// <param name="wordsPerElement">The number of 32-bit significand words per element.</param>
    public GpuBigFloatArray(GpuWorkspace workspace, int length, int wordsPerElement)
    {
        this = CaptureGate.Run(workspace, workspace, length, wordsPerElement, Allocate, "new GpuBigFloatArray");
    }

    private static GpuBigFloatArray Allocate(GpuWorkspace workspace, int length, int wordsPerElement)
    {
        var significands = new GpuBigUIntArray(workspace, length, wordsPerElement);
        GpuBigUIntArray exponents = default;
        try
        {
            exponents = new GpuBigUIntArray(workspace, length, 1);
            return new GpuBigFloatArray(significands, exponents, new GpuBigUIntArray(workspace, length, 1));
        }
        catch
        {
            exponents.Dispose();
            significands.Dispose();
            throw;
        }
    }

    internal GpuBigFloatArray(
        [TakesOwnership] GpuBigUIntArray significands,
        [TakesOwnership] GpuBigUIntArray exponents,
        [TakesOwnership] GpuBigUIntArray signs)
    {
        if (significands.Length != exponents.Length || significands.Length != signs.Length)
        {
            throw new ArgumentException("Significands, Exponents, and Signs array lengths must match.");
        }

        Significands = significands;
        Exponents = exponents;
        Signs = signs;
    }

    /// <summary>
    /// Gets a view of the specified element; reads its exponent and sign back from the device.
    /// </summary>
    /// <param name="index">The index of the element.</param>
    /// <returns>
    /// A borrowed view of the element's significand with its exponent and sign. It lives only inside the calling method
    /// (a <see langword="ref struct"/>) and must not be used after this array is disposed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the array.</exception>
    public GpuBigFloatView GetElement(int index) => ((GpuBigFloatArrayView)this).GetElement(index);

    /// <summary>
    /// Copies the specified scalar <see cref="GpuBigFloat"/> value into the element at <paramref name="index"/>.
    /// </summary>
    /// <param name="index">The target element index.</param>
    /// <param name="value">The floating-point value to store; a <see cref="GpuBigFloat"/> converts implicitly.</param>
    /// <exception cref="OverflowException">The significand of <paramref name="value"/> is wider than the element and the
    /// exponent of the rounded value does not fit in <see cref="int"/>.</exception>
    /// <remarks>
    /// A significand of <see cref="WordsPerElement"/> words or fewer is copied as it is (zero-extended), so the element
    /// holds the value exactly. A wider significand is rounded toward zero to <c>32·WordsPerElement</c> bits, like the
    /// other <see cref="GpuBigFloat"/> operations (<see cref="IGpuBigFloatArithmetic.Normalize"/>): its top bit moves to
    /// the top of the element, the bits below the element are dropped and the exponent grows by the same shift; zero is
    /// stored as positive zero. Storing a wide value reads its bit length back to the host once.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="value"/> and this array do not belong to one <see cref="GpuWorkspace"/>.</exception>
    public void SetElement(int index, scoped GpuBigFloatView value) =>
        CaptureGate.Run(Workspace, this, index, value,
            static (self, index, value) => self.SetElementCore(index, value));

    private void SetElementCore(int index, scoped GpuBigFloatView value)
    {
        WorkspaceChecks.ThrowIfDifferent(Workspace, "this", value.Significand.Workspace, nameof(value));
        var destSig = Significands.GetElement(index);
        var destExp = Exponents.GetElement(index);
        var destSign = Signs.GetElement(index);

        var workspace = Workspace;
        var provider = workspace.Provider;
        var stream = workspace.OperationStream;
        var valueWords = value.Significand.NumWords;

        int exponent;
        bool isNegative;
        if (valueWords <= WordsPerElement)
        {
            if (valueWords < WordsPerElement)
            {
                provider.ClearMemoryAsync(destSig.DevicePointer, WordsPerElement, stream);
            }

            provider.CopyDeviceToDevice(destSig.DevicePointer, value.Significand.DevicePointer, valueWords, stream);
            exponent = value.Exponent;
            isNegative = value.IsNegative;
        }
        else
        {
            // Round toward zero to the element width (#629), with the arithmetic the operators use.
            var arithmetic = GpuWorkspaceArithmetic.FloatArithmetic(workspace);
            var context = GpuWorkspaceArithmetic.CreateContext(workspace);
            var operand = new GpuFloatOperand(value.Significand.Handle, value.Exponent, value.IsNegative);
            var rounded = arithmetic.Normalize(ref context, in operand, destSig.Handle);
            exponent = rounded.Exponent;
            isNegative = rounded.IsNegative;
        }

        // The values travel in the commands (memsets), so a CUDA graph capture records no host buffer
        provider.WriteWord(destExp.DevicePointer, 0, unchecked((uint)exponent), stream);
        provider.WriteWord(destSign.DevicePointer, 0, isNegative ? 1u : 0u, stream);
    }

    /// <summary>
    /// Creates a zero-allocation sub-slice of this GPU floating-point array.
    /// </summary>
    /// <param name="elementOffset">The starting element index of the slice.</param>
    /// <param name="elementCount">The number of elements in the slice.</param>
    /// <returns>
    /// A borrowed view of the elements. It lives only inside the calling method (a <see langword="ref struct"/>) and must
    /// not be used after this array is disposed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The range is not inside the array.</exception>
    public GpuBigFloatArrayView Slice(int elementOffset, int elementCount) =>
        ((GpuBigFloatArrayView)this).Slice(elementOffset, elementCount);

    /// <summary>
    /// Returns a range of elements as a <see cref="GpuBigFloatArray"/> that does not own the buffers, for the internal
    /// plumbing that needs the owned type; disposing it frees nothing.
    /// </summary>
    /// <param name="elementOffset">The starting element index.</param>
    /// <param name="elementCount">The number of elements.</param>
    /// <returns>A borrowed <see cref="GpuBigFloatArray"/>.</returns>
    internal GpuBigFloatArray BorrowSlice(int elementOffset, int elementCount) =>
        Slice(elementOffset, elementCount).AsBorrowed();

    /// <summary>
    /// Indicates whether the current instance refers to the same significand, exponent, and sign array buffers and
    /// shape as another <see cref="GpuBigFloatArray"/>.
    /// </summary>
    /// <param name="other">A <see cref="GpuBigFloatArray"/> to compare with this instance.</param>
    /// <returns>
    /// <see langword="true"/> if <see cref="Significands"/>, <see cref="Exponents"/>, and <see cref="Signs"/> all equal
    /// those of <paramref name="other"/> (<see cref="GpuBigUIntArray.Equals(GpuBigUIntArray)"/>); otherwise,
    /// <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// <see cref="Equals(GpuBigFloatArray)"/> and <see cref="GetHashCode"/> compare buffer identity and array shape
    /// rather than element values, and never read device memory; both also work on <see langword="default"/> or
    /// disposed instances.
    /// </remarks>
    public bool Equals(GpuBigFloatArray other) =>
        Significands.Equals(other.Significands) &&
        Exponents.Equals(other.Exponents) &&
        Signs.Equals(other.Signs);

    /// <summary>
    /// Determines whether the specified object is equal to the current instance.
    /// </summary>
    /// <param name="obj">The object to compare with the current instance.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="obj"/> is a <see cref="GpuBigFloatArray"/> and equals the current
    /// instance; otherwise, <see langword="false"/>.
    /// </returns>
    public override bool Equals(object? obj) => obj is GpuBigFloatArray other && Equals(other);

    /// <summary>
    /// Returns a hash code based on the significand, exponent, and sign buffer identities and shapes, consistent with
    /// <see cref="Equals(GpuBigFloatArray)"/>.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(Significands, Exponents, Signs);

    /// <summary>
    /// Releases the GPU global device memory resources allocated for the underlying buffers.
    /// </summary>
    public void Dispose()
    {
        Significands.Dispose();
        Exponents.Dispose();
        Signs.Dispose();
    }
}
