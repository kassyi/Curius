namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

/// <summary>
/// Integer Sum / Max / Min over a vector: converts the elements to (N + 1)-word two's complement (offset binary for
/// Max / Min), reduces them in passes of <see cref="ChunkSize"/> elements, and lets a finalize kernel write the
/// magnitude into the destination and a 2-word header (<c>[0]</c>: bit 0 = negative, bit 1 = the magnitude does not
/// fit in N words; <c>[1]</c>: the number of reduced elements), which is the only readback.
/// </summary>
internal abstract class VectorReductionExpressionBase : IGpuBigIntExpression, IBitBoundedExpression, IGpuMathExpressionNode, IDisposable
{
    private const int ChunkSize = 256;

    private readonly IGpuBigIntVectorExpression _vector;

    // One entry per pass: the pass reduces up to BatchSize elements into GridDimX partial results. Built from the
    // capacity, with one pass even for a single element, so that every non-empty input goes through the finalize
    // kernel. With a device count each pass derives its own batch on the device, and the blocks past it write nothing.
    private readonly List<(int GridDimX, int BatchSize)> _passes;

    // [0]: the converted elements; [1 + i]: the output of pass i. All (N + 1) words per element.
    private readonly List<GpuBigUIntArray> _buffers = [];
    private readonly uint[] _headerHost = new uint[2];
    private GpuBigUInt? _header;

    /// <summary>
    /// The bound of the result in bits: an element's (Max and Min choose one), or the bound of the sum (Sum).
    /// </summary>
    public virtual long Bits => _vector.BitsPerElement;

    /// <summary>The width of the result: the words of <see cref="Bits"/>.</summary>
    public int NumWords => BigIntWidths.Words(Bits);

    /// <summary>The words of one element of the vector.</summary>
    protected int ElementWords => _vector.WordsPerElement;

    /// <summary>The vector reduced.</summary>
    protected IGpuBigIntVectorExpression Vector => _vector;

    /// <summary>The vector reduced, for the workspace walk of the tree that holds the reduction.</summary>
    internal IGpuBigIntVectorExpression VectorOperand => _vector;

    /// <summary>
    /// The width of the accumulator: one word more than the elements, so that the magnitude of every element, and of
    /// any sum of fewer than 2^31 elements, fits in two's complement.
    /// </summary>
    private int AccumulatorWords => ElementWords + 1;

    protected abstract bool UseOffsetBinary { get; }

    /// <summary>
    /// The reduction of an empty vector throws <see cref="InvalidOperationException"/> (Max / Min), as
    /// <c>System.Linq</c> does; otherwise it is 0 (Sum).
    /// </summary>
    protected abstract bool EmptyIsError { get; }

    protected VectorReductionExpressionBase([TakesOwnership] IGpuBigIntVectorExpression vector)
    {
        _vector = vector;
        _passes = ReductionPasses.Plan(vector.Capacity, ChunkSize);
    }

    /// <summary>
    /// Evaluates the reduction. The magnitude is written into <paramref name="targetResult"/>, or into a new buffer
    /// that the caller owns when it is <see langword="null"/>; the returned value wraps that buffer.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="targetResult"/> has fewer than <see cref="NumWords"/> words. A wider one receives the magnitude
    /// in its first <see cref="NumWords"/> words and zeros above them.
    /// </exception>
    /// <exception cref="InvalidOperationException">The vector is empty and the reduction is Max or Min.</exception>
    /// <exception cref="NotSupportedException">The workspace stream is capturing a CUDA graph.</exception>
    public GpuBigInt Evaluate(GpuWorkspace workspace, GpuBigUInt? targetResult = null)
    {
        ThrowIfCannotEvaluate(workspace, targetResult);
        var evaluated = EvaluateSource(workspace);

        var destination = targetResult ?? new GpuBigUInt(workspace, NumWords);
        try
        {
            // An empty Sum also goes through the finalize kernel, which writes +0 and a count of 0.
            EnsureBuffers(workspace);
            var header = _header ?? throw new InvalidOperationException("The reduction header was not allocated.");
            // The kernels write NumWords words; a wider caller's target gets zeros above them
            Reduce(workspace, evaluated, ResultBuffers.Head(destination, NumWords), header);
            ResultBuffers.ClearAbove(destination, NumWords);
            return ReadHeader(workspace, destination, header);
        }
        catch when (!targetResult.HasValue)
        {
            destination.Dispose();
            throw;
        }
    }

    // Everything that refuses the evaluation before a launch: a target of another width, a capture (the sign, the
    // emptiness and the overflow are read back from the header, which a capture cannot record), and
    // Max / Min of a static empty vector, which has no passes and no value to return
    private void ThrowIfCannotEvaluate(GpuWorkspace workspace, GpuBigUInt? targetResult)
    {
        DeviceCounted.ThrowIfCpuFallback(workspace);
        if (targetResult is { } target && target.NumWords < NumWords)
        {
            throw new ArgumentException($"Destination buffer must have at least {NumWords} words.",
                nameof(targetResult));
        }

        CaptureChecks.ThrowIfCapturing(workspace, "The result header of a vector Sum, Max or Min",
            "Evaluate them directly; Count of a chain without a division or a square root can be captured.");

        if (_passes.Count == 0)
        {
            // A static empty vector is not evaluated, so nothing else checks its workspaces
            VectorWorkspaceChecks.ThrowIfOther(_vector, workspace, targetResult?.Workspace);
        }

        if (_passes.Count == 0 && EmptyIsError)
        {
            throw new InvalidOperationException("Sequence contains no elements");
        }
    }

    // The elements and their count. A static empty vector is not evaluated: no element is read, and its nodes would
    // launch empty grids.
    private VectorEvaluation EvaluateSource(GpuWorkspace workspace)
    {
        if (_passes.Count == 0)
        {
            return new VectorEvaluation(default, DeviceElementCount.Static(0));
        }

        var evaluated = DeviceCounted.Evaluate(_vector, workspace);
        if (evaluated.Storage.WordsPerElement != ElementWords)
        {
            // The kernels read the elements and size the accumulator with the element width.
            throw new InvalidOperationException(
                $"The vector evaluated to {evaluated.Storage.WordsPerElement} words per element, not {ElementWords}.");
        }

        return evaluated;
    }

    // The only readback: the sign, the overflow and the number of reduced elements
    private GpuBigInt ReadHeader(GpuWorkspace workspace, GpuBigUInt destination, GpuBigUInt header)
    {
        workspace.Provider.CopyDeviceToHost(_headerHost, header.DevicePointer, 2, workspace.Stream);
        if (_headerHost[1] == 0u && EmptyIsError)
        {
            // Reached when the count is known only on the device (after Where); a static empty vector stopped before
            // the launch.
            throw new InvalidOperationException("Sequence contains no elements");
        }

        if ((_headerHost[0] & 2u) != 0u)
        {
            // The result is as wide as the bound of the reduction; the finalize kernel never sets this bit for it
            throw new InvalidOperationException($"The reduction does not fit in {NumWords} words.");
        }

        return new GpuBigInt(destination, (_headerHost[0] & 1u) != 0u);
    }

    private void EnsureBuffers(GpuWorkspace workspace)
    {
        if (_header.HasValue)
        {
            return;
        }

        // Allocate everything first and keep it only when every allocation succeeded, so that a failed allocation
        // leaves nothing half-built behind for the next evaluation.
        var buffers = new List<GpuBigUIntArray>(_passes.Count + 1);
        try
        {
            buffers.Add(new GpuBigUIntArray(workspace, _vector.Capacity, AccumulatorWords));
            foreach (var pass in _passes)
            {
                buffers.Add(new GpuBigUIntArray(workspace, pass.GridDimX, AccumulatorWords));
            }

            var header = new GpuBigUInt(workspace, 2);
            _buffers.AddRange(buffers);
            _header = header;
        }
        catch
        {
            foreach (var buffer in buffers)
            {
                buffer.Dispose();
            }

            throw;
        }
    }

    private void Reduce(GpuWorkspace workspace, VectorEvaluation evaluated, GpuBigUInt destination, GpuBigUInt header)
    {
        // Whole warps: the block-wide max reductions of the chunk kernels combine lanes of full warps only.
        var blockDimX = (uint)Math.Min(1024, (AccumulatorWords + 31) & ~31);
        var countContext = evaluated.Count.ToContext();

        ConvertToAccumulator(workspace, evaluated.Storage, blockDimX);
        var reduced = RunPasses(workspace, countContext, blockDimX);
        LaunchFinalize(workspace, reduced, countContext, destination, header, blockDimX);
    }

    // Converts the whole capacity into the accumulator buffer (the passes read only the elements). An empty vector
    // (the empty view) has nothing to convert: a grid of 0 blocks is an invalid launch.
    private void ConvertToAccumulator(GpuWorkspace workspace, GpuBigIntArrayView source, uint blockDimX)
    {
        if (source.IsEmpty)
        {
            return;
        }

        var convertCtx = new GpuBigIntVectorKernels.AotContexts.VectorSignConvert
        {
            Source = new GpuBigIntVectorKernels.AotContexts.SignedVectorOperandReadOnly
            {
                Limbs = source.Values.ToProxy(),
                Signs = source.Signs.ToProxy(),
                NumWords = ElementWords
            },
            Dest = _buffers[0].ToProxy(),
            DestWords = AccumulatorWords,
            BatchSize = source.Length
        };

        if (UseOffsetBinary)
        {
            GpuBigIntVectorKernels.LaunchVectorSignMagnitudeToOffsetBinaryKernelPtr(
                convertCtx, (uint)source.Length, 1, 1, blockDimX, 1, 1, 0, workspace.Stream);
        }
        else
        {
            GpuBigIntVectorKernels.LaunchVectorSignMagnitudeToTwosComplementKernelPtr(
                convertCtx, (uint)source.Length, 1, 1, blockDimX, 1, 1, 0, workspace.Stream);
        }
    }

    // Runs the passes over the accumulator buffers; returns the buffer that holds the reduced accumulator (the converted
    // elements themselves when there is no pass, which the finalize kernel does not read for a count of 0)
    private CuriusArrayProxy RunPasses(
        GpuWorkspace workspace,
        GpuBigIntVectorKernels.AotContexts.ElementCount countContext,
        uint blockDimX)
    {
        var currentInput = _buffers[0].ToProxy();
        for (var i = 0; i < _passes.Count; i++)
        {
            var currentOutput = _buffers[i + 1].ToProxy();
            var chunkCtx = new GpuBigIntVectorKernels.AotContexts.VectorReductionChunk
            {
                A = currentInput,
                Result = currentOutput,
                NumWords = AccumulatorWords,
                Count = countContext,
                PassIndex = i,
                ChunkSize = ChunkSize
            };

            DispatchChunkKernel(workspace, chunkCtx, (uint)_passes[i].GridDimX, blockDimX);
            currentInput = currentOutput;
        }

        return currentInput;
    }

    // Writes the magnitude into the destination and the sign, the overflow and the count into the header
    private void LaunchFinalize(
        GpuWorkspace workspace,
        CuriusArrayProxy reduced,
        GpuBigIntVectorKernels.AotContexts.ElementCount countContext,
        GpuBigUInt destination,
        GpuBigUInt header,
        uint blockDimX)
    {
        var finalizeCtx = new GpuBigIntVectorKernels.AotContexts.VectorReductionFinalize
        {
            Source = reduced,
            Destination = destination.ToProxy(),
            Header = header.ToProxy(),
            SourceWords = AccumulatorWords,
            ResultWords = NumWords,
            Count = countContext,
            OffsetBinary = UseOffsetBinary
        };

        GpuBigIntVectorKernels.LaunchVectorReductionFinalizeKernelPtr(
            finalizeCtx, 1, 1, 1, blockDimX, 1, 1, 0, workspace.Stream);
    }

    protected abstract void DispatchChunkKernel(
        GpuWorkspace workspace,
        GpuBigIntVectorKernels.AotContexts.VectorReductionChunk chunkCtx,
        uint gridDimX,
        uint blockDimX);

    public void Dispose()
    {
        foreach (var buffer in _buffers)
        {
            buffer.Dispose();
        }

        _buffers.Clear();
        if (_header.HasValue)
        {
            _header.Value.Dispose();
            _header = null;
        }

        _vector.Dispose();
    }
}
