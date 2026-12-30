using System;
using System.ComponentModel;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Runtime.Aot;

/// <summary>
/// The device memory calls and waits of the generated CUDA launchers, made in relaxed stream capture mode.
/// </summary>
/// <remarks>
/// <para>
/// While a stream is being captured into a CUDA graph, the driver refuses these calls also for a launch on another
/// stream, invalidates the capture, and ends the process with an access violation while a context of
/// <c>cuCtxCreate</c> is alive in it. In relaxed mode they succeed, and the capture goes on
/// (<see cref="RelaxedDriverCalls"/>).
/// </para>
/// <para>
/// The mode of the calling thread is changed for the driver calls of one member only and is restored when the member
/// returns or throws. The kernel launch, and the code of the caller that a launcher runs (the <c>Span</c> of a
/// <c>Memory&lt;T&gt;</c>), keep the mode of the caller. Calls that follow each other share one change of the mode
/// (<see cref="AllocateAndCopy"/>). The one launch made in relaxed mode is that of
/// <see cref="LaunchCooperativeWithScratch"/>, which runs no code of the caller.
/// </para>
/// <para>
/// A launch that conflicts with a capture in relaxed mode as well throws an <see cref="InvalidOperationException"/>
/// before it allocates or launches anything (<see cref="ThrowIfCapturing(IntPtr, string)"/>,
/// <see cref="LaunchErrorRecords.NextLaunchEpoch"/>). A module launcher on another stream, whose copy back conflicts,
/// throws before the launch but after it copied its arguments to the device (<see cref="ThrowIfCopyBackConflicts"/>).
/// </para>
/// <para>
/// Generated launchers call these members; code that launches a kernel itself does not need them.
/// </para>
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class LaunchDriverCalls
{
    /// <summary>Allocates device memory in the order of <paramref name="stream"/>.</summary>
    /// <param name="device">The address of the allocation; zero when it failed.</param>
    /// <param name="bytes">The size in bytes, greater than 0.</param>
    /// <param name="stream">The stream of the launch.</param>
    /// <exception cref="CudaException">The driver refused the allocation.</exception>
    public static void Allocate(out IntPtr device, IntPtr bytes, IntPtr stream) =>
        CudaException.ThrowIfError(RelaxedDriverCalls.MemAllocAsync(out device, bytes, stream));

    /// <summary>
    /// Allocates device memory, copies <paramref name="bytes"/> bytes of <paramref name="source"/> into it and waits
    /// for <paramref name="stream"/>.
    /// </summary>
    /// <param name="device">
    /// The address of the allocation. It is assigned before the copy, so that the launcher frees it also when the copy
    /// throws; zero when the allocation failed.
    /// </param>
    /// <param name="source">The host memory, which stays pinned during the call.</param>
    /// <param name="bytes">The size in bytes, greater than 0.</param>
    /// <param name="stream">The stream of the launch.</param>
    /// <exception cref="CudaException">A driver call failed.</exception>
    public static void AllocateAndCopy(out IntPtr device, IntPtr source, IntPtr bytes, IntPtr stream) =>
        CudaException.ThrowIfError(RelaxedDriverCalls.MemAllocAsyncAndCopy(out device, source, bytes, stream));

    /// <summary>Copies host memory to the device and waits for <paramref name="stream"/>.</summary>
    /// <param name="device">The device address.</param>
    /// <param name="source">The host memory, which stays pinned during the call.</param>
    /// <param name="bytes">The size in bytes.</param>
    /// <param name="stream">The stream of the launch.</param>
    /// <exception cref="CudaException">A driver call failed.</exception>
    public static void CopyToDevice(IntPtr device, IntPtr source, IntPtr bytes, IntPtr stream)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuMemcpyHtoDAsync_v2(device, source, bytes, stream));
        Wait(stream);
    }

    /// <summary>Copies device memory to the host and waits for <paramref name="stream"/>.</summary>
    /// <param name="destination">The host memory, which stays pinned during the call.</param>
    /// <param name="device">The device address.</param>
    /// <param name="bytes">The size in bytes.</param>
    /// <param name="stream">The stream of the launch.</param>
    /// <exception cref="CudaException">A driver call failed.</exception>
    public static void CopyToHost(IntPtr destination, IntPtr device, IntPtr bytes, IntPtr stream)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuMemcpyDtoHAsync_v2(destination, device, bytes, stream));
        Wait(stream);
    }

    /// <summary>Waits for the work of <paramref name="stream"/>.</summary>
    /// <param name="stream">The stream of the launch.</param>
    /// <exception cref="CudaException">The driver refused the wait, or the work of the stream failed.</exception>
    public static void Wait(IntPtr stream) =>
        CudaException.ThrowIfError(RelaxedDriverCalls.StreamSynchronize(stream));

    /// <summary>Waits for all work of the current context.</summary>
    /// <remarks>
    /// The wait covers every stream of the context, so it fails and invalidates the capture while a non-blocking stream
    /// of the context is being captured, which no query shows beforehand.
    /// </remarks>
    /// <exception cref="CudaException">
    /// A stream of the context is being captured, or the work of a stream failed.
    /// </exception>
    public static void WaitForContext() => CudaException.ThrowIfError(RelaxedDriverCalls.CtxSynchronize());

    /// <summary>Frees device memory in the order of <paramref name="stream"/>.</summary>
    /// <param name="device">The address of the allocation.</param>
    /// <param name="stream">The stream of the launch.</param>
    /// <returns>
    /// The result of the driver. A launcher frees in its <c>finally</c> block, where a failure must not replace the
    /// exception of the launch, so the member does not throw.
    /// </returns>
    public static CUresult Free(IntPtr device, IntPtr stream) => RelaxedDriverCalls.MemFreeAsync(device, stream);

    /// <summary>
    /// Allocates the scratch of a cooperative launch, launches the kernel and frees the scratch, all in the order of
    /// <paramref name="stream"/> and with one change of the capture mode.
    /// </summary>
    /// <remarks>
    /// For a launcher that has nothing to do between the launch and the release. The member does not throw for a failed
    /// call: the launcher throws after the mode of the thread is restored, so that no exception filter or first-chance
    /// handler of the user runs in relaxed mode.
    /// </remarks>
    /// <param name="scratch">
    /// Gets the address of the scratch before the launch; an element of <paramref name="kernelParams"/> points to it.
    /// The memory is freed when the member returns.
    /// </param>
    /// <param name="scratchBytes">The size of the scratch in bytes, greater than 0.</param>
    /// <param name="hfunc">The kernel function of the launch.</param>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory of the launch, in bytes.</param>
    /// <param name="stream">The stream of the launch.</param>
    /// <param name="kernelParams">The addresses of the kernel arguments.</param>
    /// <returns>
    /// The result of the allocation when it failed, and that of the launch otherwise.
    /// <see cref="CooperativeLaunchLimit.ThrowIfError"/> turns both into the exception that a separate allocation and a
    /// separate launch give: it treats only <see cref="CUresult.CudaErrorCooperativeLaunchTooLarge"/> in a special way,
    /// which an allocation or a change of the mode never returns.
    /// </returns>
    public static unsafe CUresult LaunchCooperativeWithScratch(IntPtr* scratch, IntPtr scratchBytes, IntPtr hfunc,
        uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX, uint blockDimY, uint blockDimZ,
        uint sharedMemBytes, IntPtr stream, void** kernelParams) =>
        RelaxedDriverCalls.LaunchCooperativeWithScratch<RelaxedDriverCalls.ScratchLaunchDriver>(scratch, scratchBytes,
            new CooperativeLaunch(hfunc, gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, sharedMemBytes,
                stream, kernelParams));

    /// <summary>
    /// Throws when a launch on <paramref name="stream"/> that waits for it conflicts with a capture: the stream is
    /// being captured itself, or it is the default stream and a blocking stream of the context is being captured. The
    /// capture goes on.
    /// </summary>
    /// <param name="stream">The stream of the launch.</param>
    /// <param name="kernel">The kernel as the user wrote it.</param>
    /// <exception cref="InvalidOperationException">The launch conflicts with a capture.</exception>
    public static void ThrowIfCapturing(IntPtr stream, string kernel) =>
        CudaException.ThrowIfError(ThrowIfCapturing(stream, launcherWaits: true, kernel, out _));

    /// <summary>
    /// Throws when a launch on another stream copies its results back on the default stream while a blocking stream of
    /// the context is being captured. The capture goes on.
    /// </summary>
    /// <param name="kernel">The kernel as the user wrote it.</param>
    /// <exception cref="InvalidOperationException">A blocking stream of the context is being captured.</exception>
    public static void ThrowIfCopyBackConflicts(string kernel)
    {
        var result = CudaDriverApi.cuStreamIsCapturing(IntPtr.Zero, out _);
        if (result == CUresult.CudaErrorStreamCaptureImplicit)
        {
            throw new InvalidOperationException(
                $"Curius: kernel '{kernel}' cannot be launched: its results are copied back on the default stream, " +
                "which waits for the blocking streams of the context, and one of them is being captured into a " +
                "CUDA Graph. End the capture first, or create the captured stream as non-blocking.");
        }

        CudaException.ThrowIfError(result);
    }

    // Asks the driver for the capture status of the stream and throws for a launch that conflicts with the capture; any
    // other failure of the query is returned.
    // [WHY] The driver reports the capture of a blocking stream of the context for the default stream as a failure of
    // the query, which leaves the capture valid. No launch on the default stream succeeds then, and most of them
    // invalidate the capture, so all of them are refused; a launch on the captured stream itself is recorded unless its
    // launcher waits
    internal static CUresult ThrowIfCapturing(IntPtr stream, bool launcherWaits, string kernel,
        out CUstreamCaptureStatus status)
    {
        var result = CudaDriverApi.cuStreamIsCapturing(stream, out status);
        if (result == CUresult.CudaErrorStreamCaptureImplicit)
        {
            throw new InvalidOperationException(
                $"Curius: kernel '{kernel}' cannot be launched on the default stream, which waits for the blocking " +
                "streams of the context, while one of them is being captured into a CUDA Graph. Pass another stream " +
                "to the launch, end the capture first, or create the captured stream as non-blocking.");
        }

        if (launcherWaits && result == CUresult.CudaSuccess && status != CUstreamCaptureStatus.None)
        {
            throw new InvalidOperationException(
                $"Curius: kernel '{kernel}' cannot be launched on a stream that is being captured into a CUDA Graph: " +
                "the launch method waits for the stream, which a capture cannot record. End the capture first, or " +
                "launch on another stream.");
        }

        return result;
    }
}
