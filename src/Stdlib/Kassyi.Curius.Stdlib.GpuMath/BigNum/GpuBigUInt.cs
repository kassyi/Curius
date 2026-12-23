

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// Represents an arbitrary-precision unsigned integer stored in NVIDIA GPU global device memory.
/// </summary>
/// <remarks>
/// <para><b>Performance:</b> Backed by GPU device memory handles allocated from <see cref="GpuWorkspace.MemoryManager"/>.</para>
/// <para><b>Memory Management:</b> Implements <see cref="IDisposable"/> to return allocated GPU device memory to the pool.</para>
/// <para><b>Expression Trees:</b> Supports deferred expression compilation and operator fusion via overloaded arithmetic operators.</para>
/// <para><b>Thread Safety:</b> Value-type wrapper semantics; safe for concurrent reads across threads when distinct instances are used.</para>
/// <para><b>Equality:</b> <see cref="Equals(GpuBigUInt)"/> and <see cref="GetHashCode"/> tell whether two instances refer to
/// the same device buffer and never read device memory; <c>==</c>, <c>!=</c> and <see cref="CompareTo(GpuBigUInt)"/>
/// compare values on the GPU. The two differ on purpose, as <c>==</c> and <see cref="double.Equals(double)"/> differ for
/// <see cref="double.NaN"/>.</para>
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
[GenerateGpuNumberOperators]
public readonly partial struct GpuBigUInt : IGpuBigUIntExpression, IGpuMathExpressionNode, IGpuBigNumber<GpuBigUInt>
{
    /// <summary>
    /// Gets the <see cref="GpuWorkspace"/> associated with this GPU integer instance.
    /// </summary>
    public GpuWorkspace Workspace { get; }

    /// <summary>
    /// Gets the underlying GPU memory handle tracking device buffer allocation and lifetime.
    /// </summary>
    public GpuBigIntMemoryHandle Handle { get; }

    /// <inheritdoc/>
    public GpuBigUInt Magnitude => this;

    /// <inheritdoc/>
    public int Exponent => 0;

    /// <inheritdoc/>
    public bool IsNegative => false;

    /// <inheritdoc/>
    public bool CanBeNegative => false;

    /// <inheritdoc/>
    public long EffectiveScale => GetBitLength();

    /// <inheritdoc/>
    static bool IGpuBigNumber<GpuBigUInt>.AdditionIsExact => true;

    /// <inheritdoc/>
    public static GpuBigUInt Create([TakesOwnership] GpuBigUInt magnitude, int exponent, bool isNegative)
    {
        if (exponent != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(exponent), "Integer exponent must be zero.");
        }

        if (isNegative && !magnitude.IsZero())
        {
            throw new ArgumentOutOfRangeException(nameof(isNegative), "Unsigned number cannot be negative.");
        }

        return magnitude;
    }

    /// <summary>
    /// Gets the raw 64-bit device memory pointer to the first limb word in GPU global address space.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The buffer has been freed (this value or a copy of it was disposed).</exception>
    public IntPtr DevicePointer => Handle.DevicePointer;

    /// <summary>
    /// Gets the number of 32-bit unsigned integer limbs (words) allocated for this big integer.
    /// </summary>
    public int NumWords => Handle.IsDefault ? 0 : Handle.NumWords;

    /// <summary>
    /// Returns a native array proxy struct representing this GPU buffer for P/Invoke AOT context structs.
    /// </summary>
    /// <returns>A native array proxy struct.</returns>
    /// <exception cref="InvalidOperationException">
    /// The workspace was created on the GPU and <see cref="GpuKernelLoader.IsCpuFallbackMode"/> is on now, or the
    /// reverse.
    /// </exception>
    public CuriusArrayProxy ToProxy()
    {
        Workspace?.ThrowIfExecutionModeChanged();
        return new CuriusArrayProxy { Data = DevicePointer, Length = NumWords };
    }

    /// <summary>
    /// Implicitly converts this <see cref="GpuBigUInt"/> to <see cref="CuriusArrayProxy"/>.
    /// </summary>
    /// <param name="value">The value to convert.</param>
    /// <remarks>
    /// This provides a convenient syntax for passing GPU big integer buffers to native marshal context structs.
    /// </remarks>
    public static implicit operator CuriusArrayProxy(GpuBigUInt value) => value.ToProxy();

    /// <summary>
    /// Gets a value indicating whether this value owns its device buffer: disposing it returns the buffer to the pool.
    /// </summary>
    /// <remarks>
    /// A value created by a constructor or returned by an operation that allocates owns its buffer. A borrowed value (a
    /// view of another value or of an array, wrapped in a <see cref="GpuBigUInt"/> by the internal plumbing) does not,
    /// and disposing it does nothing.
    /// </remarks>
    public bool OwnsBuffer => Handle.OwnsBuffer;

    internal GpuBigUInt(GpuWorkspace workspace, GpuBigIntMemoryHandle handle)
    {
        Workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        Handle = handle;
    }

    // Memory that belongs to someone outside GpuMath: never freed or reused here
    internal GpuBigUInt(GpuWorkspace workspace, int numWords, IntPtr preAllocatedPointer)
    {
        Workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        Handle = GpuBigIntMemoryHandle.CreateExternal(new GpuBigIntDeviceBuffer(preAllocatedPointer, numWords, null));
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuBigUInt"/> struct allocating zero-filled GPU device memory.
    /// </summary>
    /// <param name="workspace">The GPU workspace managing memory allocations and kernel dispatch.</param>
    /// <param name="numWords">The number of 32-bit words to allocate.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="workspace"/> is <see langword="null"/>.</exception>
    public GpuBigUInt(GpuWorkspace workspace, int numWords)
    {
        Workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        if (numWords <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(numWords), "Number of words must be greater than zero.");
        }

        Handle = Workspace.MemoryManager.Allocate(numWords);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuBigUInt"/> struct initialized with data copied from host memory.
    /// </summary>
    /// <param name="workspace">The GPU workspace managing memory allocations and kernel dispatch.</param>
    /// <param name="hostData">An array of 32-bit limb words in little-endian order to copy to device memory.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="workspace"/> or <paramref name="hostData"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">
    /// The workspace stream is capturing a CUDA graph: create the value before the capture.
    /// </exception>
    public GpuBigUInt(GpuWorkspace workspace, uint[] hostData)
    {
        Workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        ArgumentNullException.ThrowIfNull(hostData);
        if (hostData.Length == 0)
        {
            throw new ArgumentException("Data cannot be empty.", nameof(hostData));
        }

        Handle = CaptureGate.Run(workspace, workspace, hostData, hostData.Length, Upload, "new GpuBigUInt(uint[])").Handle;
    }

    // A new buffer with the first numWords words of hostData; a CUDA graph capture refuses the copy
    private static GpuBigUInt Upload(GpuWorkspace workspace, uint[] hostData, int numWords)
    {
        var result = new GpuBigUInt(workspace, numWords);
        try
        {
            workspace.Provider.CopyHostToDevice(result.DevicePointer, hostData, numWords, workspace.OperationStream);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets a deferred expression representing this instance, or evaluates and assigns a deferred expression into this instance in-place.
    /// The expression may read this instance (<c>d.Value = d / b</c>); the result is the one of a separate buffer.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The assigned expression has more words than this instance; nothing is written.
    /// </exception>
    public GpuBigUIntExpr Value
    {
        get => new(this);
        set => value.Node.Evaluate(Workspace, this);
    }

    /// <summary>
    /// Creates a deferred expression representing the bitwise NOT (one's complement) of an unsigned big integer.
    /// </summary>
    /// <param name="leftOperand">The operand to invert.</param>
    /// <returns>A <see cref="GpuBigUIntExpr"/> representing the bitwise NOT operation.</returns>
    public static GpuBigUIntExpr operator ~(GpuBigUInt leftOperand) =>
        new(new BitwiseNotExpression(leftOperand));

    /// <summary>
    /// Increments the specified <see cref="GpuBigUInt"/> by 1 on the GPU in-place.
    /// </summary>
    /// <param name="operand">The big integer to increment.</param>
    /// <returns>The incremented <see cref="GpuBigUInt"/> instance.</returns>
    /// <remarks>
    /// The width stays the same: incrementing the largest value of the width is a domain error, reported as
    /// <see cref="OverflowException"/> at the next read of the workspace stream (thrown here in CPU fallback mode).
    /// </remarks>
    public static GpuBigUInt operator ++(GpuBigUInt operand)
    {
        GpuBigIntMath.Add(operand, 1u, operand);
        return operand;
    }

    /// <summary>
    /// Decrements the specified <see cref="GpuBigUInt"/> by 1 on the GPU in-place.
    /// </summary>
    /// <param name="operand">The big integer to decrement.</param>
    /// <returns>The decremented <see cref="GpuBigUInt"/> instance.</returns>
    /// <remarks>
    /// Decrementing zero is a domain error, reported as <see cref="OverflowException"/> at the next read of the
    /// workspace stream (thrown here in CPU fallback mode).
    /// </remarks>
    public static GpuBigUInt operator --(GpuBigUInt operand)
    {
        GpuBigIntMath.Sub(operand, 1u, operand);
        return operand;
    }


    /// <summary>
    /// Copies all limb words from GPU device memory to a newly allocated host array.
    /// </summary>
    /// <returns>An array of 32-bit unsigned integers representing the limbs in little-endian order.</returns>
    public uint[] ToHostArray() =>
        CaptureGate.Run(Workspace, this,
            static self => self.ToHostArrayCore());

    private uint[] ToHostArrayCore()
    {
        var hostData = new uint[NumWords];
        Workspace.Provider.CopyDeviceToHost(hostData, DevicePointer, NumWords, Workspace.OperationStream);
        return hostData;
    }

    /// <summary>
    /// Asynchronously copies all limb words from GPU device memory to a newly allocated host array, without blocking
    /// the calling thread while work queued on the workspace stream completes.
    /// </summary>
    /// <param name="cancellationToken">A token that stops waiting; queued device work is not canceled.</param>
    /// <returns>An array of 32-bit unsigned integers representing the limbs in little-endian order.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async ValueTask<uint[]> ToHostArrayAsync(CancellationToken cancellationToken = default)
    {
        var hostData = new uint[NumWords];
        await Workspace.Provider
            .CopyDeviceToHostAsync(hostData, DevicePointer, NumWords, Workspace.OperationStream, cancellationToken)
            .ConfigureAwait(false);
        return hostData;
    }

    /// <summary>
    /// Clears (zeros out) a range of limb words in GPU device memory.
    /// </summary>
    /// <param name="offsetWords">The word offset within this buffer from which to start clearing.</param>
    /// <param name="numWords">The number of words to clear, or <see langword="null"/> to clear until the end of the buffer.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="offsetWords"/> is negative or greater than <see cref="NumWords"/>, or
    /// <paramref name="numWords"/> is negative or reaches past the end of the buffer.
    /// </exception>
    public void Clear(int offsetWords = 0, int? numWords = null)
    {
        if (Handle.IsDefault)
        {
            // The default value has no words and no workspace: only the range is checked
            ClearCore(offsetWords, numWords);
        }
        else
        {
            CaptureGate.Run(Workspace, this, offsetWords, numWords,
                static (self, offsetWords, numWords) => self.ClearCore(offsetWords, numWords));
        }
    }

    private void ClearCore(int offsetWords, int? numWords)
    {
        ThrowIfOffsetOutOfRange(offsetWords, NumWords, nameof(offsetWords));
        var wordsToClear = numWords ?? (NumWords - offsetWords);
        ThrowIfCountOutOfRange(wordsToClear, NumWords - offsetWords, nameof(numWords));
        if (wordsToClear == 0)
        {
            return;
        }

        // A memset, not a copy: a CUDA graph capture records it with no host pointer, so the launched graph clears
        Workspace.Provider.ClearMemoryAsync(IntPtr.Add(DevicePointer, offsetWords * 4), wordsToClear, Workspace.OperationStream);
    }

    /// <summary>
    /// Copies limb words from another value or view to this instance in GPU device memory.
    /// </summary>
    /// <param name="source">The source words; a <see cref="GpuBigUInt"/> converts implicitly.</param>
    /// <param name="destOffsetWords">The word offset within this destination buffer.</param>
    /// <param name="srcOffsetWords">The word offset within the source buffer.</param>
    /// <param name="numWords">The number of words to copy, or <see langword="null"/> to copy as many words as fit.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An offset is negative or greater than the word count of its buffer, or <paramref name="numWords"/> is negative
    /// or reaches past the end of the source or of this buffer.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> and this instance do not belong to one <see cref="GpuWorkspace"/>.</exception>
    public void CopyFrom(scoped GpuBigUIntView source, int destOffsetWords = 0, int srcOffsetWords = 0,
        int? numWords = null) =>
        CaptureGate.Run(Workspace, this, source, destOffsetWords, srcOffsetWords, numWords,
            static (self, source, destOffsetWords, srcOffsetWords, numWords) =>
                self.CopyFromCore(source, destOffsetWords, srcOffsetWords, numWords));

    private void CopyFromCore(scoped GpuBigUIntView source, int destOffsetWords, int srcOffsetWords, int? numWords)
    {
        WorkspaceChecks.ThrowIfDifferent(Workspace, "this", source.Workspace, nameof(source));
        ThrowIfOffsetOutOfRange(destOffsetWords, NumWords, nameof(destOffsetWords));
        ThrowIfOffsetOutOfRange(srcOffsetWords, source.NumWords, nameof(srcOffsetWords));
        var wordsAvailable = Math.Min(NumWords - destOffsetWords, source.NumWords - srcOffsetWords);
        var wordsToCopy = numWords ?? wordsAvailable;
        ThrowIfCountOutOfRange(wordsToCopy, wordsAvailable, nameof(numWords));
        if (wordsToCopy == 0)
        {
            return;
        }

        var destPtr = IntPtr.Add(DevicePointer, destOffsetWords * 4);
        var srcPtr = IntPtr.Add(source.DevicePointer, srcOffsetWords * 4);
        Workspace.Provider.CopyDeviceToDevice(destPtr, srcPtr, wordsToCopy, Workspace.OperationStream);
    }

    /// <summary>
    /// Copies the most significant limb words from GPU device memory to a host array.
    /// </summary>
    /// <param name="wordCount">The number of top words to copy.</param>
    /// <returns>A host array containing the most significant limb words.</returns>
    public uint[] GetTopWords(int wordCount) =>
        CaptureGate.Run(Workspace, this, wordCount,
            static (self, wordCount) => self.GetTopWordsCore(wordCount));

    private uint[] GetTopWordsCore(int wordCount)
    {
        if (wordCount > NumWords)
        {
            wordCount = NumWords;
        }

        var hostData = new uint[wordCount];
        var srcPtr = IntPtr.Add(DevicePointer, (NumWords - wordCount) * 4);
        Workspace.Provider.CopyDeviceToHost(hostData, srcPtr, wordCount, Workspace.OperationStream);
        return hostData;
    }

    /// <summary>
    /// Asynchronously copies the most significant limb words from GPU device memory to a host array, without blocking
    /// the calling thread while work queued on the workspace stream completes.
    /// </summary>
    /// <param name="wordCount">The number of top words to copy.</param>
    /// <param name="cancellationToken">A token that stops waiting; queued device work is not canceled.</param>
    /// <returns>A host array containing the most significant limb words.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async ValueTask<uint[]> GetTopWordsAsync(int wordCount, CancellationToken cancellationToken = default)
    {
        if (wordCount > NumWords)
        {
            wordCount = NumWords;
        }

        var hostData = new uint[wordCount];
        var srcPtr = IntPtr.Add(DevicePointer, (NumWords - wordCount) * 4);
        await Workspace.Provider
            .CopyDeviceToHostAsync(hostData, srcPtr, wordCount, Workspace.OperationStream, cancellationToken)
            .ConfigureAwait(false);
        return hostData;
    }

    /// <summary>
    /// Compares this instance to another <see cref="GpuBigUInt"/> and returns an integer indicating their relative magnitude.
    /// </summary>
    /// <param name="other">The <see cref="GpuBigUInt"/> to compare with this instance.</param>
    /// <returns>
    /// A signed integer that indicates the relative values of this instance and <paramref name="other"/>:
    /// Less than zero if this instance is less than <paramref name="other"/>,
    /// Zero if this instance equals <paramref name="other"/>,
    /// Greater than zero if this instance is greater than <paramref name="other"/>.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="other"/> and this instance do not belong to one <see cref="GpuWorkspace"/>.</exception>
    public int CompareTo(GpuBigUInt other)
    {
        WorkspaceChecks.ThrowIfDifferent(Workspace, "this", other.Workspace, nameof(other));
        return Workspace.Provider.CompareTo(Workspace, this, other);
    }

    /// <summary>
    /// Compares this instance to a view and returns an integer indicating their relative magnitude.
    /// </summary>
    /// <param name="other">The view to compare with this instance, for example an element of a <see cref="GpuBigUIntArray"/>.</param>
    /// <returns>Less than zero, zero or greater than zero as this value is less than, equal to or greater than <paramref name="other"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="other"/> and this instance do not belong to one <see cref="GpuWorkspace"/>.</exception>
    public int CompareTo(scoped GpuBigUIntView other)
    {
        WorkspaceChecks.ThrowIfDifferent(Workspace, "this", other.Workspace, nameof(other));
        return Workspace.Provider.CompareTo(Workspace, this, other.AsBorrowedBigUInt());
    }

    /// <summary>
    /// Determines whether the specified object is equal to the current instance.
    /// </summary>
    /// <param name="obj">The object to compare with the current instance.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="GpuBigUInt"/> and equals the current instance; otherwise, <see langword="false"/>.</returns>
    public override bool Equals(object? obj) => obj is GpuBigUInt other && Equals(other);

    /// <summary>
    /// Indicates whether the current instance refers to the same device buffer as another <see cref="GpuBigUInt"/>.
    /// </summary>
    /// <param name="other">A <see cref="GpuBigUInt"/> to compare with this instance.</param>
    /// <returns>
    /// <see langword="true"/> if both instances have the same <see cref="Handle"/> (the same words of the same allocation);
    /// otherwise, <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// Unlike the value-equal float types, <see cref="Equals(GpuBigUInt)"/> and <see cref="GetHashCode"/> compare the
    /// identity of the buffer: two separately allocated buffers holding the same value are not equal. Use
    /// <c>==</c> or <see cref="CompareTo(GpuBigUInt)"/> to compare values on the GPU. Neither member reads device memory,
    /// so both also work on a disposed value.
    /// </remarks>
    public bool Equals(GpuBigUInt other) => Handle.Equals(other.Handle);

    /// <summary>
    /// Returns the hash code of the buffer identity, consistent with <see cref="Equals(GpuBigUInt)"/>.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override int GetHashCode() => Handle.GetHashCode();

    /// <summary>
    /// Returns a string representation of the <see cref="GpuBigUInt"/> instance for debugging.
    /// </summary>
    /// <returns>A string containing the word count and the handle; it does not read device memory.</returns>
    public override string ToString() => $"GpuBigUInt(Words={NumWords}, {Handle})";

    /// <summary>
    /// Clears a single 32-bit limb word at the specified word index in GPU device memory.
    /// </summary>
    /// <param name="wordIndex">The 0-based word index to clear.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="wordIndex"/> is negative or not less than <see cref="NumWords"/>.
    /// </exception>
    public void ClearWord(int wordIndex) =>
        CaptureGate.Run(Workspace, this, wordIndex,
            static (self, wordIndex) => self.ClearWordCore(wordIndex));

    private void ClearWordCore(int wordIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(wordIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(wordIndex, NumWords);
        Workspace.Provider.WriteWord(DevicePointer, wordIndex, 0u, Workspace.OperationStream);
    }

    // An offset may point at the end of the buffer (an empty range) but not past it
    private static void ThrowIfOffsetOutOfRange(int offset, int length, string paramName)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset, paramName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, length, paramName);
    }

    // A word count from an offset may not reach past the words that remain after it
    private static void ThrowIfCountOutOfRange(int count, int remaining, string paramName)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count, paramName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, remaining, paramName);
    }

    /// <summary>
    /// Creates a new <see cref="GpuBigUInt"/> initialized to $2^{\text{bitIndex}}$ ($1 \ll \text{bitIndex}$).
    /// </summary>
    /// <param name="workspace">The GPU workspace managing memory and device copy.</param>
    /// <param name="numWords">The total word capacity of the resulting big integer.</param>
    /// <param name="bitIndex">The 0-based bit position to set to 1.</param>
    /// <returns>A newly allocated <see cref="GpuBigUInt"/> representing $2^{\text{bitIndex}}$.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="bitIndex"/> is negative, or at least <c>32 * <paramref name="numWords"/></c>, where
    /// $2^{\text{bitIndex}}$ does not fit the words.
    /// </exception>
    public static GpuBigUInt CreatePowerOfTwo(GpuWorkspace workspace, int numWords, int bitIndex) =>
        CaptureGate.Run(workspace, workspace, numWords, bitIndex, CreatePowerOfTwoCore);

    private static GpuBigUInt CreatePowerOfTwoCore(GpuWorkspace workspace, int numWords, int bitIndex)
    {
        // Checked before the allocation, so a rejected call leaks no buffer
        ArgumentOutOfRangeException.ThrowIfNegative(bitIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((long)bitIndex, 32L * numWords, nameof(bitIndex));
        var result = new GpuBigUInt(workspace, numWords);
        var wordIndex = bitIndex / 32;
        var bitOffset = bitIndex % 32;
        // The value travels in the command (a memset), so a CUDA graph capture records no host buffer
        workspace.Provider.WriteWord(result.DevicePointer, wordIndex, 1u << bitOffset, workspace.OperationStream);

        return result;
    }

    /// <summary>
    /// Releases the underlying GPU global device memory handle back to the workspace memory pool.
    /// </summary>
    /// <remarks>
    /// A borrowed value (an element or slice of an array, or another view that does not own its buffer) frees nothing.
    /// Disposing a second copy of an owning value does nothing either.
    /// </remarks>
    public void Dispose()
    {
        if (Workspace != null && !Handle.IsDefault && Handle.OwnsBuffer)
        {
            Workspace.Free(Handle);
        }
    }

    /// <summary>
    /// Returns a view of the same words that does not own the buffer; disposing the view does nothing.
    /// </summary>
    /// <returns>A borrowed <see cref="GpuBigUInt"/>, valid while this value is not disposed.</returns>
    internal GpuBigUInt AsBorrowed() => new(Workspace, Handle.Borrow());

    /// <summary>
    /// Returns a view of <paramref name="numWords"/> words of this value from word <paramref name="wordOffset"/> that
    /// does not own the buffer; disposing the view does nothing.
    /// </summary>
    /// <param name="wordOffset">The first word of the view.</param>
    /// <param name="numWords">The number of words of the view.</param>
    /// <returns>A borrowed <see cref="GpuBigUInt"/>, valid while this value is not disposed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The range is not inside this value.</exception>
    internal GpuBigUInt BorrowWords(int wordOffset, int numWords) =>
        Handle.Slice(wordOffset, numWords).AsBorrowedBigUInt(Workspace);

    /// <summary>
    /// Determines whether the value of this instance is 0 (zero).
    /// </summary>
    /// <returns><see langword="true"/> if all limb words equal 0; otherwise, <see langword="false"/>.</returns>
    public bool IsZero() => Workspace.Provider.IsZero(Workspace, this);

    /// <summary>
    /// Determines whether the value of this instance is 1 (one).
    /// </summary>
    /// <returns><see langword="true"/> if the value equals 1; otherwise, <see langword="false"/>.</returns>
    public bool IsOne() => Workspace.Provider.IsOne(Workspace, this);

    /// <summary>
    /// Calculates the minimum number of bits required to represent this big integer without leading zeros.
    /// </summary>
    /// <returns>The bit length of the number, or 0 if the value is zero.</returns>
    public int GetBitLength() => Workspace.Provider.GetBitLength(Workspace, this);

    /// <summary>
    /// Calculates the minimum number of bytes required to represent this big integer.
    /// </summary>
    /// <returns>The byte length of the number, or 1 if the value is zero.</returns>
    public int GetByteCount()
    {
        var bitLength = GetBitLength();
        return bitLength == 0 ? 1 : (bitLength + 7) / 8;
    }

    /// <summary>
    /// Determines whether the value is an even integer.
    /// </summary>
    /// <returns><see langword="true"/> if the least significant bit is 0; otherwise, <see langword="false"/>.</returns>
    public bool GetIsEven() =>
        CaptureGate.Run(Workspace, this,
            static self => self.GetIsEvenCore());

    private bool GetIsEvenCore()
    {
        var word = Workspace.Provider.ReadWord(DevicePointer, stream: Workspace.OperationStream);
        return (word & 1) == 0;
    }

    /// <summary>
    /// Determines whether the most significant bit in the highest word is set (used for two's complement sign tracking).
    /// </summary>
    /// <returns><see langword="true"/> if the MSB of the highest word is set; otherwise, <see langword="false"/>.</returns>
    public bool GetIsNegative() =>
        CaptureGate.Run(Workspace, this,
            static self => self.GetIsNegativeCore());

    private bool GetIsNegativeCore()
    {
        var word = Workspace.Provider.ReadWord(DevicePointer, NumWords - 1, Workspace.OperationStream);
        return (word & 0x80000000) != 0;
    }

    /// <summary>
    /// Sets or clears the most significant bit in the highest word (used for two's complement sign tracking).
    /// </summary>
    /// <param name="value"><see langword="true"/> to set the sign bit; <see langword="false"/> to clear it.</param>
    public void SetIsNegative(bool value) =>
        CaptureGate.Run(Workspace, this, value,
            static (self, value) => self.SetIsNegativeCore(value));

    private void SetIsNegativeCore(bool value)
    {
        var word = Workspace.Provider.ReadWord(DevicePointer, NumWords - 1, Workspace.OperationStream);
        if (value)
        {
            word |= 0x80000000;
        }
        else
        {
            word &= 0x7FFFFFFF;
        }

        Workspace.Provider.WriteWord(DevicePointer, NumWords - 1, word, Workspace.OperationStream);
    }

    /// <summary>
    /// Computes the square of this number in-place on the GPU.
    /// </summary>
    /// <param name="logicalWords">The logical number of limb words in the input operand.</param>
    /// <returns><see langword="true"/> if the square operation succeeded; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="NumWords"/> is less than <c>logicalWords * 2</c>.</exception>
    public bool Square(int logicalWords) =>
        CaptureGate.Run(Workspace, this, logicalWords,
            static (self, logicalWords) => self.SquareCore(logicalWords));

    private bool SquareCore(int logicalWords)
    {
        if (NumWords < logicalWords * 2)
        {
            throw new InvalidOperationException(
                $"Square requires the destination buffer to have at least {logicalWords * 2} words, but only has {NumWords}.");
        }

        return Workspace.Provider.Square(Workspace, DevicePointer, logicalWords);
    }

    /// <summary>
    /// Allocates a new <see cref="GpuBigUInt"/> with the specified target word capacity and copies this instance's limbs into it.
    /// </summary>
    /// <param name="targetWords">The target word capacity of the new buffer, at least <see cref="NumWords"/>.</param>
    /// <returns>A new <see cref="GpuBigUInt"/> padded with zero words to <paramref name="targetWords"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="targetWords"/> is below <see cref="NumWords"/>: <c>PadTo</c> only widens. Narrow a value with
    /// <see cref="GpuBigUIntExpr.Fit"/> (checked) or <see cref="GpuBigUIntExpr.Truncate"/> (unchecked).
    /// </exception>
    public GpuBigUInt PadTo(int targetWords) =>
        CaptureGate.Run(Workspace, this, targetWords,
            static (self, targetWords) => self.PadToCore(targetWords));

    private GpuBigUInt PadToCore(int targetWords)
    {
        if (targetWords < NumWords)
        {
            throw new ArgumentOutOfRangeException(nameof(targetWords), targetWords,
                $"PadTo only widens; the value has {NumWords} words. Narrow it with Fit (checked) or Truncate " +
                "(unchecked).");
        }

        var result = new GpuBigUInt(Workspace, targetWords);
        var copyWords = Math.Min(NumWords, targetWords);
        Workspace.Provider.CopyDeviceToDevice(result.DevicePointer, DevicePointer, copyWords, Workspace.OperationStream);
        return result;
    }

    /// <summary>
    /// Copies this value into a new buffer of <paramref name="words"/> words, padding with zero words or dropping the
    /// words above <paramref name="words"/>. For callers that know the value fits (its words above are zero), such as
    /// a buffer trimmed to the bit length of its value; <see cref="PadTo"/> only widens.
    /// </summary>
    internal GpuBigUInt CopyToWidth(int words)
    {
        var result = new GpuBigUInt(Workspace, words);
        Workspace.Provider.CopyDeviceToDevice(result.DevicePointer, DevicePointer, Math.Min(NumWords, words),
            Workspace.OperationStream);
        return result;
    }

    /// <summary>
    /// Creates a new <see cref="GpuBigUInt"/> instance from a .NET standard <see cref="BigInteger"/> value.
    /// </summary>
    /// <param name="workspace">The GPU workspace managing memory allocations.</param>
    /// <param name="val">The <see cref="BigInteger"/> value to convert.</param>
    /// <param name="minWords">The minimum word capacity to allocate on the GPU.</param>
    /// <returns>A newly allocated <see cref="GpuBigUInt"/> containing the magnitude of <paramref name="val"/>.</returns>
    /// <exception cref="NotSupportedException">
    /// The workspace stream is capturing a CUDA graph and <paramref name="val"/> is not zero: create the value before the
    /// capture.
    /// </exception>
    public static GpuBigUInt FromBigInteger(GpuWorkspace workspace, BigInteger val, int minWords = 0) =>
        CaptureGate.Run(workspace, workspace, val, minWords, FromBigIntegerCore);

    private static GpuBigUInt FromBigIntegerCore(GpuWorkspace workspace, BigInteger val, int minWords)
    {
        val = BigInteger.Abs(val);
        if (val.IsZero)
        {
            return new GpuBigUInt(workspace, Math.Max(1, minWords));
        }

        var byteCount = val.GetByteCount(isUnsigned: true);
        var words = (byteCount + 3) / 4;
        var allocWords = Math.Max(words, minWords);
        var hostData = ArrayPool<uint>.Shared.Rent(allocWords);
        try
        {
            val.WriteLimbs(hostData.AsSpan(0, allocWords));
            return Upload(workspace, hostData, allocWords);
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(hostData);
        }
    }

    /// <summary>
    /// Copies limb data from GPU device memory and reconstructs a .NET standard <see cref="BigInteger"/>.
    /// </summary>
    /// <param name="isNegative"><see langword="true"/> to return a negative <see cref="BigInteger"/>; otherwise, <see langword="false"/>.</param>
    /// <returns>A .NET <see cref="BigInteger"/> representing the value stored in GPU memory.</returns>
    public BigInteger ToBigInteger(bool isNegative = false) =>
        CaptureGate.Run(Workspace, this, isNegative,
            static (self, isNegative) => self.ToBigIntegerCore(isNegative));

    private BigInteger ToBigIntegerCore(bool isNegative)
    {
        var hostData = ArrayPool<uint>.Shared.Rent(NumWords);
        try
        {
            Workspace.Provider.CopyDeviceToHost(hostData, DevicePointer, NumWords, Workspace.OperationStream);
            return BigIntExtensions.ToBigInteger(hostData.AsSpan(0, NumWords), isNegative);
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(hostData);
        }
    }

    /// <summary>
    /// Asynchronously copies limb data from GPU device memory and reconstructs a .NET standard <see cref="BigInteger"/>,
    /// without blocking the calling thread while work queued on the workspace stream completes.
    /// </summary>
    /// <param name="isNegative"><see langword="true"/> to return a negative <see cref="BigInteger"/>; otherwise, <see langword="false"/>.</param>
    /// <param name="cancellationToken">A token that stops waiting; queued device work is not canceled.</param>
    /// <returns>A .NET <see cref="BigInteger"/> representing the value stored in GPU memory.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async ValueTask<BigInteger> ToBigIntegerAsync(bool isNegative = false,
        CancellationToken cancellationToken = default)
    {
        var hostData = ArrayPool<uint>.Shared.Rent(NumWords);
        try
        {
            await Workspace.Provider
                .CopyDeviceToHostAsync(hostData, DevicePointer, NumWords, Workspace.OperationStream, cancellationToken)
                .ConfigureAwait(false);
            return BigIntExtensions.ToBigInteger(hostData.AsSpan(0, NumWords), isNegative);
        }
        finally
        {
            // Safe even after cancellation: the asynchronous copy never writes to the destination once canceled.
            ArrayPool<uint>.Shared.Return(hostData);
        }
    }

    /// <summary>
    /// Computes the modular multiplicative inverse of this instance modulo <paramref name="modulus"/>.
    /// </summary>
    /// <param name="modulus">The modulus operand; a <see cref="GpuBigUInt"/> converts implicitly.</param>
    /// <returns>A new <see cref="GpuBigUInt"/> containing the modular inverse ($x \equiv \text{this}^{-1} \pmod{\text{modulus}}$).</returns>
    /// <exception cref="ArgumentException"><paramref name="modulus"/> and this instance do not belong to one <see cref="GpuWorkspace"/>.</exception>
    public GpuBigUInt ModInverse(scoped GpuBigUIntView modulus) =>
        CaptureGate.Run(Workspace, this, modulus,
            static (self, modulus) => self.ModInverseCore(modulus));

    private GpuBigUInt ModInverseCore(scoped GpuBigUIntView modulus)
    {
        // Before the result is allocated: the call below would throw and leave the allocation to the pool
        WorkspaceChecks.ThrowIfDifferent(Workspace, "this", modulus.Workspace, nameof(modulus));
        var result = new GpuBigUInt(Workspace, NumWords);
        try
        {
            GpuBigIntMath.ModInverse(this, modulus, result);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Divides this unsigned big integer by a 32-bit unsigned integer scalar on the GPU.
    /// </summary>
    /// <param name="divisor">The 32-bit unsigned scalar divisor.</param>
    /// <returns>A tuple containing the newly allocated quotient <see cref="GpuBigUInt"/> and the 32-bit remainder.</returns>
    /// <exception cref="DivideByZeroException">Thrown when <paramref name="divisor"/> is zero.</exception>
    public (GpuBigUInt Quotient, uint Remainder) DivideByUInt32(uint divisor) =>
        CaptureGate.Run(Workspace, this, divisor,
            static (self, divisor) => self.DivideByUInt32Core(divisor));

    private (GpuBigUInt Quotient, uint Remainder) DivideByUInt32Core(uint divisor)
    {
        var quotient = new GpuBigUInt(Workspace, NumWords);
        try
        {
            var remainder = GpuBigIntMath.DivideByUInt32(this, divisor, quotient);
            return (quotient, remainder);
        }
        catch
        {
            quotient.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Dispatches the visitor to evaluate or process this <see cref="GpuBigUInt"/> node in an expression tree.
    /// </summary>
    /// <param name="visitor">The expression visitor instance.</param>
    /// <returns>A <see cref="ScopedBigIntMemory"/> wrapping the evaluated memory handle.</returns>
    public ScopedBigIntMemory Accept(scoped ref BigIntExpressionVisitor visitor) =>
        visitor.VisitGpuUIntBigInteger(this);

    /// <inheritdoc/>
    static GpuBigUInt IGpuBigNumber<GpuBigUInt>.operator +(GpuBigUInt left, GpuBigUInt right) =>
        (left + right).Node.Evaluate(left.Workspace);

    /// <inheritdoc/>
    static GpuBigUInt IGpuBigNumber<GpuBigUInt>.operator -(GpuBigUInt left, GpuBigUInt right) =>
        (left - right).Node.Evaluate(left.Workspace);

    /// <inheritdoc/>
    static GpuBigUInt IGpuBigNumber<GpuBigUInt>.operator *(GpuBigUInt left, GpuBigUInt right) =>
        (left * right).Node.Evaluate(left.Workspace);

    /// <inheritdoc/>
    static GpuBigUInt IGpuBigNumber<GpuBigUInt>.operator /(GpuBigUInt left, GpuBigUInt right) =>
        (left / right).Node.Evaluate(left.Workspace);
}
