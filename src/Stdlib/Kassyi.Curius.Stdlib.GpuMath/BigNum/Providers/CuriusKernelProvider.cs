
namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers;

/// <summary>
/// Execution provider implementing arbitrary-precision BigInteger arithmetic via pre-compiled Curius GPU kernels.
/// </summary>
/// <remarks>
/// <para>
/// <b>[WHY]:</b> Acts as a unified facade for Curius GPU arithmetic, delegating specialized operations to dedicated sub-handlers
/// (<see cref="KernelMemoryHandler"/>, <see cref="KernelBasicMathHandler"/>, <see cref="KernelAdvancedMathHandler"/>, <see cref="KernelGraphHandler"/>)
/// while automatically falling back to <see cref="CSharpCpuBigIntProvider"/> when running in CPU fallback or non-GPU testing modes.
/// </para>
/// <para>
/// <b>Zero-Allocation:</b> Relies on pooled memory and kernel launches with zero managed heap allocations in the critical execution loop.
/// </para>
/// <para>
/// <b>Thread Safety:</b> Thread-safe across concurrent stream executions and kernel dispatches.
/// </para>
/// <para>
/// <b>Execution mode:</b> an operation on a workspace that was created in the other execution mode throws
/// <see cref="InvalidOperationException"/>. The methods that take only a pointer cannot check it.
/// </para>
/// </remarks>
public sealed class CuriusKernelProvider : IGpuExecutionProvider
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="CuriusKernelProvider"/>.
    /// </summary>
    public static readonly CuriusKernelProvider Instance = new();

    private readonly KernelMemoryHandler _memory = new();
    private readonly KernelBasicMathHandler _basicMath = new();
    private readonly KernelAdvancedMathHandler _advancedMath = new();
    private readonly KernelGraphHandler _graph = new();

    internal KernelAdvancedMathHandler KernelAdvancedMath => _advancedMath;

    internal KernelBasicMathHandler KernelBasicMath => _basicMath;

    private IGpuMemoryProvider MemoryProvider =>
        GpuKernelLoader.IsCpuFallbackMode ? CSharpCpuBigIntProvider.Instance : _memory;

    // The provider of an operation on the numbers of workspace. The provider is a singleton that a caller can hold, so
    // the execution mode is checked here and not only where the workspace hands the provider out
    private IGpuBasicMathProvider BasicMath(GpuWorkspace workspace)
    {
        workspace.ThrowIfExecutionModeChanged();
        return GpuKernelLoader.IsCpuFallbackMode ? CSharpCpuBigIntProvider.Instance : _basicMath;
    }

    private IGpuAdvancedMathProvider AdvancedMath(GpuWorkspace workspace)
    {
        workspace.ThrowIfExecutionModeChanged();
        return GpuKernelLoader.IsCpuFallbackMode ? CSharpCpuBigIntProvider.Instance : _advancedMath;
    }

    private IGpuGraphProvider GraphProvider =>
        GpuKernelLoader.IsCpuFallbackMode ? CSharpCpuBigIntProvider.Instance : _graph;


    #region IGpuMemoryProvider

    /// <inheritdoc />
    public IntPtr AllocateMemory(int numWords) => MemoryProvider.AllocateMemory(numWords);

    /// <inheritdoc />
    public void FreeMemory(IntPtr devicePointer, IntPtr stream = 0) => MemoryProvider.FreeMemory(devicePointer, stream);

    /// <inheritdoc />
    public void ClearMemoryAsync(IntPtr devicePointer, int numWords, IntPtr stream) =>
        MemoryProvider.ClearMemoryAsync(devicePointer, numWords, stream);

    /// <inheritdoc />
    public void CopyHostToDevice(IntPtr devicePointer, uint[] hostData, int numWords, IntPtr stream = 0) =>
        MemoryProvider.CopyHostToDevice(devicePointer, hostData, numWords, stream);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">An on-device correction on the stream did not converge since the
    /// previous read (see <see cref="GpuCorrectionStatus"/>).</exception>
    public void CopyDeviceToHost(uint[] hostData, IntPtr devicePointer, int numWords, IntPtr stream = 0)
    {
        // The copy waits for the stream only when it moves data, so only then can it carry the status words.
        var status = numWords > 0 ? GpuCorrectionStatus.BeginRead(stream) : null;
        try
        {
            MemoryProvider.CopyDeviceToHost(hostData, devicePointer, numWords, stream);
        }
        catch
        {
            // The read did not wait, so the next read copies the status words again.
            status?.AbandonRead();
            throw;
        }

        status?.EndRead();
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The returned task completes with it when an on-device correction on
    /// the stream did not converge since the previous read (see <see cref="GpuCorrectionStatus"/>).</exception>
    public ValueTask CopyDeviceToHostAsync(Memory<uint> hostData, IntPtr devicePointer, int numWords, IntPtr stream,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            // Nothing is read, so the status is left for the next read.
            return ValueTask.FromCanceled(cancellationToken);
        }

        var status = numWords > 0 ? GpuCorrectionStatus.BeginRead(stream) : null;
        ValueTask read;
        try
        {
            read = MemoryProvider.CopyDeviceToHostAsync(hostData, devicePointer, numWords, stream, cancellationToken);
        }
        catch
        {
            status?.AbandonRead();
            throw;
        }

        return status is { } pending ? pending.EndReadAfter(read) : read;
    }

    /// <inheritdoc />
    public void CopyDeviceToDevice(IntPtr destPointer, IntPtr srcPointer, int numWords, IntPtr stream = 0) =>
        MemoryProvider.CopyDeviceToDevice(destPointer, srcPointer, numWords, stream);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">An on-device correction on the stream did not converge since the
    /// previous read (see <see cref="GpuCorrectionStatus"/>).</exception>
    public uint ReadWord(IntPtr devicePointer, int wordOffset = 0, IntPtr stream = 0)
    {
        var status = GpuCorrectionStatus.BeginRead(stream);
        uint word;
        try
        {
            word = MemoryProvider.ReadWord(devicePointer, wordOffset, stream);
        }
        catch
        {
            status?.AbandonRead();
            throw;
        }

        status?.EndRead();
        return word;
    }

    /// <inheritdoc />
    public void WriteWord(IntPtr devicePointer, int wordOffset, uint value, IntPtr stream = 0) =>
        MemoryProvider.WriteWord(devicePointer, wordOffset, value, stream);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">An on-device correction on the stream did not converge since the
    /// previous read (see <see cref="GpuCorrectionStatus"/>).</exception>
    public void SynchronizeStream(IntPtr stream)
    {
        var status = GpuCorrectionStatus.BeginRead(stream);
        try
        {
            MemoryProvider.SynchronizeStream(stream);
        }
        catch
        {
            status?.AbandonRead();
            throw;
        }

        status?.EndRead();
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The returned task completes with it when an on-device correction on
    /// the stream did not converge since the previous read (see <see cref="GpuCorrectionStatus"/>).</exception>
    public ValueTask SynchronizeStreamAsync(IntPtr stream, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            // Nothing is awaited, so the status is left for the next read.
            return ValueTask.FromCanceled(cancellationToken);
        }

        var status = GpuCorrectionStatus.BeginRead(stream);
        ValueTask read;
        try
        {
            read = MemoryProvider.SynchronizeStreamAsync(stream, cancellationToken);
        }
        catch
        {
            status?.AbandonRead();
            throw;
        }

        return status is { } pending ? pending.EndReadAfter(read) : read;
    }

    #endregion

    #region IGpuBasicMathProvider

    /// <inheritdoc />
    public void Add(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) => BasicMath(workspace).Add(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void Sub(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) => BasicMath(workspace).Sub(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void Add(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand,
        GpuBigUInt resultBuffer) => BasicMath(workspace).Add(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void Sub(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand,
        GpuBigUInt resultBuffer) => BasicMath(workspace).Sub(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void BitwiseAnd(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) =>
        BasicMath(workspace).BitwiseAnd(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void BitwiseOr(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) =>
        BasicMath(workspace).BitwiseOr(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void BitwiseXor(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) =>
        BasicMath(workspace).BitwiseXor(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void BitwiseNot(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt resultBuffer) =>
        BasicMath(workspace).BitwiseNot(workspace, leftOperand, resultBuffer);

    /// <inheritdoc />
    public void ShiftLeft(GpuWorkspace workspace, GpuBigUInt leftOperand, int shiftBits,
        GpuBigUInt resultBuffer) => BasicMath(workspace).ShiftLeft(workspace, leftOperand, shiftBits, resultBuffer);

    /// <inheritdoc />
    public void ShiftRight(GpuWorkspace workspace, GpuBigUInt leftOperand, int shiftBits,
        GpuBigUInt resultBuffer) =>
        BasicMath(workspace).ShiftRight(workspace, leftOperand, shiftBits, resultBuffer);

    /// <inheritdoc />
    public bool Square(GpuWorkspace workspace, IntPtr devicePointer, int logicalWords) =>
        BasicMath(workspace).Square(workspace, devicePointer, logicalWords);

    /// <inheritdoc />
    public bool IsZero(GpuWorkspace workspace, GpuBigUInt leftOperand) =>
        BasicMath(workspace).IsZero(workspace, leftOperand);

    /// <inheritdoc />
    public bool IsOne(GpuWorkspace workspace, GpuBigUInt leftOperand) =>
        BasicMath(workspace).IsOne(workspace, leftOperand);

    /// <inheritdoc />
    public int GetBitLength(GpuWorkspace workspace, GpuBigUInt leftOperand) =>
        BasicMath(workspace).GetBitLength(workspace, leftOperand);

    /// <inheritdoc />
    public void ReadLeadingBits(GpuWorkspace workspace, GpuBigUInt value, out int bitLength, out ulong leadingBits) =>
        BasicMath(workspace).ReadLeadingBits(workspace, value, out bitLength, out leadingBits);

    /// <inheritdoc />
    public int CompareTo(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand) =>
        BasicMath(workspace).CompareTo(workspace, leftOperand, rightOperand);

    /// <inheritdoc />
    public uint DivideByUInt32(GpuWorkspace workspace, GpuBigUInt dividend, uint divisor,
        GpuBigUInt quotientBuffer) =>
        BasicMath(workspace).DivideByUInt32(workspace, dividend, divisor, quotientBuffer);

    #endregion

    #region IGpuAdvancedMathProvider

    /// <inheritdoc />
    public void Mul(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) => AdvancedMath(workspace).Mul(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void Mul(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand,
        GpuBigUInt resultBuffer) => AdvancedMath(workspace).Mul(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void InverseSqrtMega(GpuWorkspace workspace, GpuBigUInt targetOperand, GpuBigUInt resultBuffer,
        int marginWords, int actualBits, int iterations) => AdvancedMath(workspace).InverseSqrtMega(workspace,
        targetOperand, resultBuffer, marginWords, actualBits, iterations);

    /// <inheritdoc />
    void IGpuAdvancedMathProvider.ApproximateInverseSqrtMega(GpuWorkspace workspace, GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer, int marginWords, int actualBits, int iterations) =>
        AdvancedMath(workspace).ApproximateInverseSqrtMega(workspace, targetOperand, resultBuffer, marginWords,
            actualBits, iterations);

    /// <inheritdoc />
    bool IGpuAdvancedMathProvider.SupportsInverseSqrtLadder =>
        GpuKernelLoader.IsCpuFallbackMode
            ? ((IGpuAdvancedMathProvider)CSharpCpuBigIntProvider.Instance).SupportsInverseSqrtLadder
            : ((IGpuAdvancedMathProvider)_advancedMath).SupportsInverseSqrtLadder;

    /// <inheritdoc />
    bool IGpuAdvancedMathProvider.TryApproximateInverseSqrtLadderMega(GpuWorkspace workspace,
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, InverseSqrtLadderSchedule schedule, int marginWords,
        BigInteger seed, ReadOnlySpan<uint> topWords) =>
        AdvancedMath(workspace).TryApproximateInverseSqrtLadderMega(workspace, targetOperand, resultBuffer, schedule,
            marginWords, seed, topWords);

    /// <inheritdoc />
    public void SqrtFloorCorrection(GpuWorkspace workspace, GpuBigUInt operand, GpuBigUInt rootSquared,
        GpuBigUInt root, GpuBigUInt slack, GpuBigUInt trial) =>
        AdvancedMath(workspace).SqrtFloorCorrection(workspace, operand, rootSquared, root, slack, trial);

    /// <inheritdoc />
    public void ReciprocalMega(GpuWorkspace workspace, GpuBigUInt targetOperand, GpuBigUInt resultBuffer,
        int marginWords, int iterations, int targetBits) =>
        AdvancedMath(workspace).ReciprocalMega(workspace, targetOperand, resultBuffer,
            marginWords, iterations, targetBits);

    /// <inheritdoc />
    public void Gcd(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer) => AdvancedMath(workspace).Gcd(workspace, leftOperand, rightOperand, resultBuffer);

    /// <inheritdoc />
    public void ModInverse(GpuWorkspace workspace, GpuBigUInt value, GpuBigUInt modulus, GpuBigUInt resultBuffer) =>
        AdvancedMath(workspace).ModInverse(workspace, value, modulus, resultBuffer);

    #endregion

    #region IGpuGraphProvider

    /// <inheritdoc />
    public void BeginCapture(IntPtr stream) => GraphProvider.BeginCapture(stream);

    /// <inheritdoc />
    public IntPtr EndCapture(IntPtr stream) => GraphProvider.EndCapture(stream);

    /// <inheritdoc />
    public IntPtr InstantiateGraph(IntPtr graph) => GraphProvider.InstantiateGraph(graph);

    /// <inheritdoc />
    public void LaunchGraph(IntPtr graphExec, IntPtr stream)
    {
        GraphProvider.LaunchGraph(graphExec, stream);

        // A graph may contain a correction kernel, so the next read checks the correction status. Marked after the
        // launch, so that a read on another thread cannot consume the request before the kernel is on the stream.
        GpuCorrectionStatus.Find(stream)?.MarkPending();
    }

    /// <inheritdoc />
    public void DestroyGraph(IntPtr graph, IntPtr graphExec) => GraphProvider.DestroyGraph(graph, graphExec);

    #endregion
}
