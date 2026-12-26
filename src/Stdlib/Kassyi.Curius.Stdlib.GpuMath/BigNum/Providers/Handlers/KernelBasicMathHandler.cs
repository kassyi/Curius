
namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Dispatches elementary GPU BigInteger arithmetic, bitwise logic, and comparison operations to compiled Curius device kernels.
/// </summary>
/// <remarks>
/// <para>
/// <b>[WHY]:</b> Separates basic arithmetic kernel launches (add, sub, scalar, bitwise) from memory management and graph sequencing
/// as part of the <see cref="CuriusKernelProvider"/> facade decomposition.
/// </para>
/// <para>
/// <b>Zero-Allocation:</b> Directly invokes CUDA kernel launchers without managed allocation.
/// </para>
/// </remarks>
public sealed class KernelBasicMathHandler : IGpuBasicMathProvider
{
    private unsafe T EvaluateKernelResult<T>(GpuWorkspace workspace, int resultWords, Action<CuriusArrayProxy> launchKernel)
        where T : unmanaged
    {
        var byteSize = sizeof(T);
        using var resultBuf = workspace.RentTemp(resultWords);

        using (new GpuKernelLoader.CudaContextScope())
        {
#pragma warning disable RS0030 // Banned API: clears the result on the stream of the gate
            CudaException.ThrowIfError(CudaDriverApi.cuMemsetD8Async(resultBuf.DevicePointer, 0, byteSize,
                workspace.OperationStream));
#pragma warning restore RS0030
        }

        launchKernel(resultBuf.ToProxy());

        CaptureGate.ThrowIfCannotRead(workspace.OperationStream);

        // This wait also carries the correction status words (GpuCorrectionStatus).
        var status = workspace.CorrectionStatus?.BeginRead();

        T result;
        try
        {
            using (new GpuKernelLoader.CudaContextScope())
            {
#pragma warning disable RS0030 // Banned API: reads on the stream of the gate, after its check
                CudaException.ThrowIfError(CudaDriverApi.cuMemcpyDtoHAsync_v2((IntPtr)(&result), resultBuf.DevicePointer,
                    byteSize, workspace.OperationStream));
                CudaException.ThrowIfError(RelaxedDriverCalls.StreamSynchronize(workspace.OperationStream));
#pragma warning restore RS0030
            }
        }
        catch
        {
            // The wait did not complete, so the next read copies the status words again.
            status?.AbandonRead();
            throw;
        }

        status?.EndRead();
        GpuKernelLoader.ThrowIfDeviceError();

        return result;
    }

    /// <inheritdoc/>
    public void Add(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand,
        GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, rightOperand, resultBuffer,
            static (self, workspace, leftOperand, rightOperand, resultBuffer) =>
                self.AddCore(workspace, leftOperand, rightOperand, resultBuffer));

    private void AddCore(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand, GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        ScalarResultWidth.ThrowIfNarrower(leftOperand, resultBuffer);
        GpuBigIntScalarKernels.LaunchScalarAddKernelPtr(
            leftOperand.ToProxy(), rightOperand, resultBuffer.ToProxy(), leftOperand.NumWords,
            resultBuffer.NumWords, workspace.CorrectionStatusProxy,
            gridDimX: 1, blockDimX: ScalarResultWidth.BlockSize(leftOperand), hStream: workspace.OperationStream);
        workspace.CorrectionStatus?.MarkPending();
    }


    /// <inheritdoc/>
    public void Sub(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand,
        GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, rightOperand, resultBuffer,
            static (self, workspace, leftOperand, rightOperand, resultBuffer) =>
                self.SubCore(workspace, leftOperand, rightOperand, resultBuffer));

    private void SubCore(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand, GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        ScalarResultWidth.ThrowIfNarrower(leftOperand, resultBuffer);
        if (GridWideAddSubtract.Applies(leftOperand.NumWords))
        {
            GridWideAddSubtract.SubtractScalar(workspace, leftOperand, rightOperand, resultBuffer);
        }
        else
        {
            GpuBigIntScalarKernels.LaunchScalarSubKernelPtr(
                leftOperand.ToProxy(), rightOperand, resultBuffer.ToProxy(), leftOperand.NumWords,
                resultBuffer.NumWords, workspace.CorrectionStatusProxy,
                gridDimX: 1, blockDimX: ScalarResultWidth.BlockSize(leftOperand), hStream: workspace.OperationStream);
            workspace.ScalarSubtractLaunches.CountSingleBlock();
        }

        workspace.CorrectionStatus?.MarkPending();
    }

    /// <inheritdoc/>
    public uint DivideByUInt32(GpuWorkspace workspace, GpuBigUInt dividend, uint divisor,
        GpuBigUInt quotientBuffer) =>
        CaptureGate.Run(workspace, this, workspace, dividend, divisor, quotientBuffer,
            static (self, workspace, dividend, divisor, quotientBuffer) =>
                self.DivideByUInt32Core(workspace, dividend, divisor, quotientBuffer));

    private uint DivideByUInt32Core(GpuWorkspace workspace, GpuBigUInt dividend, uint divisor,
        GpuBigUInt quotientBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            dividend.Workspace, nameof(dividend),
            quotientBuffer.Workspace, nameof(quotientBuffer)
        );
        if (divisor == 0)
        {
            throw new DivideByZeroException();
        }

        return EvaluateKernelResult<uint>(workspace, 1, remPtr =>
        {
            GpuBigIntScalarKernels.LaunchScalarDivByUInt32KernelPtr(
                dividend.ToProxy(), divisor, quotientBuffer.ToProxy(), remPtr, dividend.NumWords,
                gridDimX: 1, blockDimX: 32, hStream: workspace.OperationStream);
        });
    }


    /// <inheritdoc/>
    public void BitwiseOr(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, rightOperand, resultBuffer,
            static (self, workspace, leftOperand, rightOperand, resultBuffer) =>
                self.BitwiseOrCore(workspace, leftOperand, rightOperand, resultBuffer));

    private void BitwiseOrCore(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            rightOperand.Workspace, nameof(rightOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        var dims = KernelGraphHandler.CalculateGridDim(leftOperand.NumWords);

        GpuBigIntKernels.LaunchBitwiseOrKernelPtr(
            leftOperand.ToProxy(), rightOperand.ToProxy(), resultBuffer.ToProxy(), leftOperand.NumWords,
            gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
    }


    /// <inheritdoc/>
    public void BitwiseXor(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, rightOperand, resultBuffer,
            static (self, workspace, leftOperand, rightOperand, resultBuffer) =>
                self.BitwiseXorCore(workspace, leftOperand, rightOperand, resultBuffer));

    private void BitwiseXorCore(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            rightOperand.Workspace, nameof(rightOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        var dims = KernelGraphHandler.CalculateGridDim(leftOperand.NumWords);

        GpuBigIntKernels.LaunchBitwiseXorKernelPtr(
            leftOperand.ToProxy(), rightOperand.ToProxy(), resultBuffer.ToProxy(), leftOperand.NumWords,
            gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
    }


    /// <inheritdoc/>
    public void BitwiseNot(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, resultBuffer,
            static (self, workspace, leftOperand, resultBuffer) =>
                self.BitwiseNotCore(workspace, leftOperand, resultBuffer));

    private void BitwiseNotCore(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        var dims = KernelGraphHandler.CalculateGridDim(leftOperand.NumWords);

        GpuBigIntKernels.LaunchBitwiseNotKernelPtr(
            leftOperand.ToProxy(), resultBuffer.ToProxy(), leftOperand.NumWords,
            gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
    }


    /// <inheritdoc/>
    public bool IsZero(GpuWorkspace workspace, GpuBigUInt leftOperand) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand,
            static (self, workspace, leftOperand) => self.IsZeroCore(workspace, leftOperand));

    private bool IsZeroCore(GpuWorkspace workspace, GpuBigUInt leftOperand)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand)
        );
        var dims = KernelGraphHandler.CalculateGridDim(leftOperand.NumWords);
        var res = EvaluateKernelResult<uint>(workspace, 1, resultPtr =>
        {
            GpuBigIntCmpKernels.LaunchIsZeroKernelPtr(
                leftOperand.ToProxy(), resultPtr, leftOperand.NumWords,
                gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
        });
        return res == 0;
    }


    /// <inheritdoc/>
    public bool IsOne(GpuWorkspace workspace, GpuBigUInt leftOperand) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand,
            static (self, workspace, leftOperand) => self.IsOneCore(workspace, leftOperand));

    private bool IsOneCore(GpuWorkspace workspace, GpuBigUInt leftOperand)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand)
        );
        var dims = KernelGraphHandler.CalculateGridDim(leftOperand.NumWords);
        var res = EvaluateKernelResult<uint>(workspace, 1, resultPtr =>
        {
            GpuBigIntCmpKernels.LaunchIsOneKernelPtr(
                leftOperand.ToProxy(), resultPtr, leftOperand.NumWords,
                gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
        });
        return res == 0;
    }


    /// <inheritdoc/>
    public int CompareTo(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, rightOperand,
            static (self, workspace, leftOperand, rightOperand) =>
                self.CompareToCore(workspace, leftOperand, rightOperand));

    private int CompareToCore(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            rightOperand.Workspace, nameof(rightOperand)
        );
        var numWords = Math.Max(leftOperand.NumWords, rightOperand.NumWords);
        var dims = KernelGraphHandler.CalculateGridDim(numWords);

        GpuBigUInt? leftPad = null;
        GpuBigUInt? rightPad = null;
        if (leftOperand.NumWords < numWords)
        {
            leftPad = leftOperand.PadTo(numWords);
        }

        if (rightOperand.NumWords < numWords)
        {
            rightPad = rightOperand.PadTo(numWords);
        }

        try
        {
            var left = (leftPad ?? leftOperand).ToProxy();
            var right = (rightPad ?? rightOperand).ToProxy();

            var val = EvaluateKernelResult<ulong>(workspace, 2, resultWords =>
            {
                // The kernel writes one ulong into the two result words
                GpuBigIntCmpKernels.LaunchCompareToKernelPtr(
                    left, right, new CuriusArrayProxy(resultWords.Data, 1), numWords,
                    gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
            });

            if (val == 0)
            {
                return 0;
            }

            var cmp = val & 0xFFFFFFFFul;
            return cmp == 2 ? 1 : -1;
        }
        finally
        {
            leftPad?.Dispose();
            rightPad?.Dispose();
        }
    }


    /// <inheritdoc/>
    public int GetBitLength(GpuWorkspace workspace, GpuBigUInt leftOperand) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand,
            static (self, workspace, leftOperand) => self.GetBitLengthCore(workspace, leftOperand));

    private int GetBitLengthCore(GpuWorkspace workspace, GpuBigUInt leftOperand)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand)
        );
        return (int)GetWideBitLength(workspace, leftOperand);
    }

    /// <summary>
    /// The bit length of <paramref name="leftOperand"/> computed on the device, as an unsigned value in a
    /// <see cref="long"/>: a buffer of 2^26 words or more has 2^31 bits or more, which a signed <see cref="int"/>
    /// cannot hold, and the kernel counts in 64 bits (a buffer of 2^27 words or more has 2^32 bits or more). Nothing of
    /// the operand is copied to the host except the length.
    /// </summary>
    /// <param name="workspace">The workspace whose stream the kernel runs on.</param>
    /// <param name="leftOperand">The operand.</param>
    /// <returns>The bit length; 0 when the operand is zero.</returns>
    internal long GetWideBitLength(GpuWorkspace workspace, GpuBigUInt leftOperand)
    {
        var dims = KernelGraphHandler.CalculateGridDim(leftOperand.NumWords);
        var res = EvaluateKernelResult<ulong>(workspace, 2, resultPtr =>
        {
            // The kernel writes one ulong; the buffer holds two words, so the length is stated in ulong elements.
            GpuBigIntCmpKernels.LaunchGetBitLengthKernelPtr(
                leftOperand.ToProxy(), new CuriusArrayProxy(resultPtr.Data, 1), leftOperand.NumWords,
                gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
        });
        return (long)res;
    }

    /// <summary>
    /// Reads the bit lengths of two operands with one wait for the stream: both lengths are computed on the device and
    /// travel in the same copy back.
    /// </summary>
    /// <param name="workspace">The workspace whose stream the kernels run on.</param>
    /// <param name="first">The first operand.</param>
    /// <param name="second">The second operand.</param>
    /// <param name="firstBitLength">The bit length of <paramref name="first"/>; 0 when it is zero.</param>
    /// <param name="secondBitLength">
    /// The bit length of <paramref name="second"/>; 0 when it is zero. A <see cref="long"/> because the bit length of
    /// a buffer of 2^26 words or more does not fit in an <see cref="int"/>.
    /// </param>
    internal void GetBitLengths(GpuWorkspace workspace, GpuBigUInt first, GpuBigUInt second,
        out int firstBitLength, out long secondBitLength)
    {
        var firstDims = KernelGraphHandler.CalculateGridDim(first.NumWords);
        var secondDims = KernelGraphHandler.CalculateGridDim(second.NumWords);

        // Result: two 64-bit lengths, the first operand's at byte 0 and the second's at byte 8.
        var res = EvaluateKernelResult<UInt128>(workspace, 4, resultPtr =>
        {
            var firstResult = new CuriusArrayProxy(resultPtr.Data, 1);
            GpuBigIntCmpKernels.LaunchGetBitLengthKernelPtr(
                first.ToProxy(), firstResult, first.NumWords,
                gridDimX: firstDims.GridSize, blockDimX: firstDims.BlockSize, hStream: workspace.OperationStream);
            var secondResult = new CuriusArrayProxy { Data = IntPtr.Add(resultPtr.Data, sizeof(ulong)), Length = 1 };
            GpuBigIntCmpKernels.LaunchGetBitLengthKernelPtr(
                second.ToProxy(), secondResult, second.NumWords,
                gridDimX: secondDims.GridSize, blockDimX: secondDims.BlockSize, hStream: workspace.OperationStream);
        });
        UnpackBitLengths(res, out firstBitLength, out secondBitLength);
    }

    /// <summary>
    /// Splits the result of <see cref="GetBitLengths"/>: the first length in the low 64 bits, the second in the high 64
    /// bits. The second stays unsigned and 64 bits wide (a length of 2^31 or more is not negative, and one of 2^32 or
    /// more does not wrap).
    /// </summary>
    internal static void UnpackBitLengths(UInt128 packed, out int firstBitLength, out long secondBitLength)
    {
        firstBitLength = (int)(ulong)packed;
        secondBitLength = (long)(ulong)(packed >> 64);
    }

    /// <inheritdoc/>
    public void ReadLeadingBits(GpuWorkspace workspace, GpuBigUInt value, out int bitLength, out ulong leadingBits) =>
        (bitLength, leadingBits) = CaptureGate.Run(workspace, this, workspace, value,
            static (self, workspace, value) =>
            {
                self.ReadLeadingBitsCore(workspace, value, out var bitLength, out var leadingBits);
                return (bitLength, leadingBits);
            });

    private void ReadLeadingBitsCore(GpuWorkspace workspace, GpuBigUInt value, out int bitLength,
        out ulong leadingBits)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            value.Workspace, nameof(value)
        );
        var dims = KernelGraphHandler.CalculateGridDim(value.NumWords);

        // Result words: [0] and [1] the 64-bit bit length (GetBitLengthKernel), [2] and [3] the leading 64 bits.
        var res = EvaluateKernelResult<UInt128>(workspace, 4, resultPtr =>
        {
            // The length is one ulong of the buffer; the leading bits kernel sees the four words (uint elements).
            GpuBigIntCmpKernels.LaunchGetBitLengthKernelPtr(
                value.ToProxy(), new CuriusArrayProxy(resultPtr.Data, 1), value.NumWords,
                gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
            GpuBigIntCmpKernels.LaunchLeadingBitsKernelPtr(
                value.ToProxy(), resultPtr, value.NumWords,
                gridDimX: 1, blockDimX: 32, hStream: workspace.OperationStream);
        });
        bitLength = (int)(ulong)res;
        leadingBits = (ulong)(res >> 64);
    }


    /// <inheritdoc />
    public void Add(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, rightOperand, resultBuffer,
            static (self, workspace, leftOperand, rightOperand, resultBuffer) =>
                self.AddCore(workspace, leftOperand, rightOperand, resultBuffer));

    private void AddCore(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            rightOperand.Workspace, nameof(rightOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        // DeviceAddSubParallel requires single block execution for warp-scan carry propagation
        var blockSize = (uint)Math.Min(Math.Max(leftOperand.NumWords, 32), 1024);
        // Round up to nearest warp
        blockSize = (blockSize + 31) / 32 * 32;

        GpuBigIntKernels.LaunchParallelAddKernelPtr(
            leftOperand.ToProxy(), rightOperand.ToProxy(), resultBuffer.ToProxy(),
            leftOperand.NumWords,
            gridDimX: 1, blockDimX: blockSize, hStream: workspace.OperationStream);
    }


    /// <inheritdoc />
    public void Sub(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, rightOperand, resultBuffer,
            static (self, workspace, leftOperand, rightOperand, resultBuffer) =>
                self.SubCore(workspace, leftOperand, rightOperand, resultBuffer));

    private void SubCore(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            rightOperand.Workspace, nameof(rightOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        // DeviceAddSubParallel requires single block execution for warp-scan carry propagation
        var blockSize = (uint)Math.Min(Math.Max(leftOperand.NumWords, 32), 1024);
        // Round up to nearest warp
        blockSize = (blockSize + 31) / 32 * 32;

        GpuBigIntKernels.LaunchParallelSubKernelPtr(
            leftOperand.ToProxy(), rightOperand.ToProxy(), resultBuffer.ToProxy(),
            leftOperand.NumWords,
            gridDimX: 1, blockDimX: blockSize, hStream: workspace.OperationStream);
    }


    /// <inheritdoc/>
    public void BitwiseAnd(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, rightOperand, resultBuffer,
            static (self, workspace, leftOperand, rightOperand, resultBuffer) =>
                self.BitwiseAndCore(workspace, leftOperand, rightOperand, resultBuffer));

    private void BitwiseAndCore(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            rightOperand.Workspace, nameof(rightOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        var dims = KernelGraphHandler.CalculateGridDim(leftOperand.NumWords);

        GpuBigIntKernels.LaunchBitwiseAndKernelPtr(
            leftOperand.ToProxy(), rightOperand.ToProxy(), resultBuffer.ToProxy(), leftOperand.NumWords,
            gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
    }


    /// <inheritdoc/>
    public void ShiftLeft(GpuWorkspace workspace, GpuBigUInt leftOperand, int shiftBits,
        GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, shiftBits, resultBuffer,
            static (self, workspace, leftOperand, shiftBits, resultBuffer) =>
                self.ShiftLeftCore(workspace, leftOperand, shiftBits, resultBuffer));

    private void ShiftLeftCore(GpuWorkspace workspace, GpuBigUInt leftOperand, int shiftBits, GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        Shift(workspace, leftOperand, shiftBits, resultBuffer, LaunchShiftLeft, LaunchShiftLeftInPlace);
    }


    /// <inheritdoc/>
    public void ShiftRight(GpuWorkspace workspace, GpuBigUInt leftOperand, int shiftBits,
        GpuBigUInt resultBuffer) =>
        CaptureGate.Run(workspace, this, workspace, leftOperand, shiftBits, resultBuffer,
            static (self, workspace, leftOperand, shiftBits, resultBuffer) =>
                self.ShiftRightCore(workspace, leftOperand, shiftBits, resultBuffer));

    private void ShiftRightCore(GpuWorkspace workspace, GpuBigUInt leftOperand, int shiftBits, GpuBigUInt resultBuffer)
    {
        WorkspaceChecks.ThrowIfDifferent(
            workspace, nameof(workspace),
            leftOperand.Workspace, nameof(leftOperand),
            resultBuffer.Workspace, nameof(resultBuffer)
        );
        Shift(workspace, leftOperand, shiftBits, resultBuffer, LaunchShiftRight, LaunchShiftRightInPlace);
    }

    // The largest operand that a shift in place runs in one block (ShiftLeftInPlaceKernel / ShiftRightInPlaceKernel).
    // Measured on an RTX 3070 Ti: the single block takes 6 us up to 8192 words and 13 us at 32768, a copy of the
    // operand and the grid kernel about 18 us at any size up to 65536 words, where the single block needs 23 us.
    internal const int InPlaceShiftMaxWords = 32768;

    // Launches a shift of operand into resultBuffer, which does not overlap it
    private delegate void GridShiftLauncher(GpuWorkspace workspace, GpuBigUInt operand, int wordShift, int bitShift,
        GpuBigUInt resultBuffer);

    // Launches a shift of value into itself
    private delegate void InPlaceShiftLauncher(GpuWorkspace workspace, GpuBigUInt value, int wordShift, int bitShift);

    // A shift whose result overlaps the operand: the grid kernels read words that other threads (of other blocks)
    // write, so the result in place goes through the single-block kernel that orders its reads, or through a copy
    private static void Shift(GpuWorkspace workspace, GpuBigUInt operand, int shiftBits, GpuBigUInt resultBuffer,
        GridShiftLauncher grid, InPlaceShiftLauncher inPlace)
    {
        var wordShift = shiftBits / 32;
        var bitShift = shiftBits % 32;
        var numWords = operand.NumWords;
        if (!DeviceRanges.Overlaps(resultBuffer.Handle, operand.Handle))
        {
            grid(workspace, operand, wordShift, bitShift, resultBuffer);
            return;
        }

        if (resultBuffer.DevicePointer == operand.DevicePointer && numWords <= InPlaceShiftMaxWords)
        {
            inPlace(workspace, resultBuffer, wordShift, bitShift);
            return;
        }

        using var copy = workspace.RentTemp(numWords);
        workspace.Provider.CopyDeviceToDevice(copy.DevicePointer, operand.DevicePointer, numWords, workspace.OperationStream);
        grid(workspace, copy, wordShift, bitShift, resultBuffer);
    }

    private static void LaunchShiftLeft(GpuWorkspace workspace, GpuBigUInt operand, int wordShift, int bitShift,
        GpuBigUInt resultBuffer)
    {
        var dims = KernelGraphHandler.CalculateGridDim(operand.NumWords);
        GpuBigIntKernels.LaunchShiftLeftKernelPtr(
            operand.ToProxy(), wordShift, bitShift, resultBuffer.ToProxy(), operand.NumWords,
            gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
    }

    private static void LaunchShiftRight(GpuWorkspace workspace, GpuBigUInt operand, int wordShift, int bitShift,
        GpuBigUInt resultBuffer)
    {
        var dims = KernelGraphHandler.CalculateGridDim(operand.NumWords);
        GpuBigIntKernels.LaunchShiftRightKernelPtr(
            operand.ToProxy(), wordShift, bitShift, resultBuffer.ToProxy(), operand.NumWords,
            gridDimX: dims.GridSize, blockDimX: dims.BlockSize, hStream: workspace.OperationStream);
    }

    private static void LaunchShiftLeftInPlace(GpuWorkspace workspace, GpuBigUInt value, int wordShift,
        int bitShift) =>
        GpuBigIntKernels.LaunchShiftLeftInPlaceKernelPtr(value.ToProxy(), wordShift, bitShift, value.NumWords,
            gridDimX: 1, blockDimX: BigIntWideOps.SingleBlockSize(value.NumWords), hStream: workspace.OperationStream);

    private static void LaunchShiftRightInPlace(GpuWorkspace workspace, GpuBigUInt value, int wordShift,
        int bitShift) =>
        GpuBigIntKernels.LaunchShiftRightInPlaceKernelPtr(value.ToProxy(), wordShift, bitShift, value.NumWords,
            gridDimX: 1, blockDimX: BigIntWideOps.SingleBlockSize(value.NumWords), hStream: workspace.OperationStream);


    /// <inheritdoc/>
    public bool Square(GpuWorkspace workspace, IntPtr devicePointer, int logicalWords) =>
        CaptureGate.Run(workspace, this, workspace, devicePointer, logicalWords,
            static (self, workspace, devicePointer, logicalWords) =>
                self.SquareCore(workspace, devicePointer, logicalWords));

    private bool SquareCore(GpuWorkspace workspace, IntPtr devicePointer, int logicalWords)
    {
        using var tempA = new GpuBigUInt(workspace, logicalWords);
        workspace.Provider.CopyDeviceToDevice(tempA.DevicePointer, devicePointer, logicalWords, workspace.OperationStream);
        using var tempResult = new GpuBigUInt(workspace, logicalWords * 2);
        GpuBigIntMath.Mul(tempA, tempA, tempResult);
        workspace.Provider.CopyDeviceToDevice(devicePointer, tempResult.DevicePointer, logicalWords * 2,
            workspace.OperationStream);
        return true;
    }
}
