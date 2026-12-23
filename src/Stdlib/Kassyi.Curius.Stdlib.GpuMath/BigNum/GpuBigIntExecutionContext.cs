namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// Encapsulates the execution state, memory manager, arithmetic provider, and CUDA stream for a GPU BigNum operation.
/// </summary>
/// <param name="gpuWorkspace">The GPU workspace managing global configuration and device allocation.</param>
/// <param name="memoryManager">The memory manager handling device buffers and temporary scratch spaces.</param>
/// <param name="arithmetic">The arithmetic provider handling low-level kernel launches.</param>
/// <param name="stream">The unmanaged CUDA stream (<c>cudaStream_t</c>) handle used for asynchronous operations.</param>
/// <remarks>
/// <para>
/// <b>Zero-Allocation:</b> As a <see langword="ref struct"/>, this context lives solely on the stack and incurs no garbage collection overhead.
/// </para>
/// </remarks>
public readonly ref struct GpuBigIntExecutionContext(
    GpuWorkspace gpuWorkspace,
    IGpuMemoryManager memoryManager,
    IGpuBigIntArithmetic arithmetic,
    IntPtr stream)
{
    /// <summary>
    /// Gets the parent GPU workspace.
    /// </summary>
    public GpuWorkspace GpuWorkspace { get; } = gpuWorkspace;

    /// <summary>
    /// Gets the memory manager responsible for device buffer allocations.
    /// </summary>
    public IGpuMemoryManager MemoryManager { get; } = memoryManager;

    /// <summary>
    /// Gets the low-level arithmetic operations provider.
    /// </summary>
    public IGpuBigIntArithmetic Arithmetic { get; } = arithmetic;

    /// <summary>
    /// Gets the CUDA stream handle associated with this execution pipeline.
    /// </summary>
    public IntPtr Stream { get; } = stream;

    /// <summary>
    /// Gets the stream that GpuMath enqueues work on: the stream of <see cref="CaptureGate"/> for a context on the stream
    /// of its workspace, and otherwise the stream the caller chose, whose captures GpuMath does not follow.
    /// </summary>
#pragma warning disable RS0030 // Banned API: the property that takes the place of the banned ones
    internal IntPtr OperationStream =>
        Stream == GpuWorkspace.BaseStream ? GpuWorkspace.OperationStream : Stream;
#pragma warning restore RS0030

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuBigIntExecutionContext"/> struct using a legacy adapter fallback for arithmetic operations.
    /// </summary>
    /// <param name="gpuWorkspace">The GPU workspace.</param>
    /// <param name="memoryManager">The memory manager.</param>
    /// <param name="stream">The CUDA stream handle.</param>
    public GpuBigIntExecutionContext(GpuWorkspace gpuWorkspace, IGpuMemoryManager memoryManager, IntPtr stream)
        : this(gpuWorkspace, memoryManager, default(LegacyProviderArithmeticAdapter), stream)
    {
    }
}

