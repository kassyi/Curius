namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// The driver calls that the driver refuses as potentially unsafe while a stream is captured in global or thread-local
/// mode, each made in relaxed capture mode (<see cref="RelaxedCaptureMode"/>).
/// </summary>
/// <remarks>
/// <para>
/// Every call that Curius makes for itself (allocation, release, a wait for its own stream, the instantiation of a
/// graph) goes through here, so that a capture of the user on another stream, thread or workspace is neither
/// invalidated nor, while a context of <c>cuCtxCreate</c> is alive, ended by an access violation of the driver. A call
/// of the user to <see cref="CudaDriverApi"/> is not changed.
/// </para>
/// <para>
/// The launch methods that Curius generates for kernels make their calls through
/// <see cref="Kassyi.Curius.Runtime.Aot.LaunchDriverCalls"/>, which uses this class. The access violation needs a
/// context of <c>cuCtxCreate</c> anywhere in the process: while one is alive, a refused call in any other context, the
/// primary one included, ends the process as well.
/// </para>
/// <para>
/// A wrapper never throws: when the mode cannot be exchanged it returns that failure and does not make the call, so
/// that a finalizer can use it. The wait for the stream that is being captured stays refused in relaxed mode too.
/// </para>
/// <para>
/// The list of functions is the refused part of <c>RelaxedDriverCallSiteTests</c>: a direct call of one of them under
/// <c>src/Runtime</c> or <c>src/Stdlib</c> fails that test.
/// </para>
/// </remarks>
internal static class RelaxedDriverCalls
{
    public static CUresult MemAlloc(out IntPtr pointer, IntPtr bytes)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            pointer = default;
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuMemAlloc_v2(out pointer, bytes);
        }
    }

    public static CUresult MemFree(IntPtr pointer)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuMemFree_v2(pointer);
        }
    }

    public static CUresult MemAllocAsync(out IntPtr pointer, IntPtr bytes, IntPtr stream)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            pointer = default;
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuMemAllocAsync(out pointer, bytes, stream);
        }
    }

    // An allocation, the copy of its content and the wait for both, in one relaxed scope. The pointer is set before the
    // copy, so that the caller can free the allocation of a failed copy
    public static CUresult MemAllocAsyncAndCopy(out IntPtr pointer, IntPtr source, IntPtr bytes, IntPtr stream)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            pointer = default;
            return entered;
        }

        using (relaxed)
        {
            var result = CudaDriverApi.cuMemAllocAsync(out pointer, bytes, stream);
            if (result == CUresult.CudaSuccess)
            {
                result = CudaDriverApi.cuMemcpyHtoDAsync_v2(pointer, source, bytes, stream);
            }

            return result == CUresult.CudaSuccess ? CudaDriverApi.cuStreamSynchronize(stream) : result;
        }
    }

    public static CUresult MemFreeAsync(IntPtr pointer, IntPtr stream)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuMemFreeAsync(pointer, stream);
        }
    }

    // A scratch allocation, the cooperative launch that uses it and its release, in one relaxed scope; the launch does
    // not run when the allocation failed, and the scratch is released once whatever the launch returned. The result is
    // the first failure of the allocation and the launch; that of the release is dropped, as for every launcher.
    // [WHY] The failure is returned and not thrown: the exception filters of the callers and the handlers of
    // AppDomain.FirstChanceException run before a finally block restores the mode, so an exception thrown in the scope
    // would run code of the user in relaxed mode, where the driver no longer reports its unsafe calls
    public static unsafe CUresult LaunchCooperativeWithScratch<TDriver>(IntPtr* scratch, IntPtr scratchBytes,
        in CooperativeLaunch launch) where TDriver : struct, IScratchLaunchDriver
    {
        *scratch = default;
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            var allocated = TDriver.Allocate(out *scratch, scratchBytes, launch.Stream);
            if (allocated != CUresult.CudaSuccess)
            {
                return allocated;
            }

            try
            {
                return TDriver.Launch(launch);
            }
            finally
            {
                TDriver.Free(*scratch, launch.Stream);
            }
        }
    }

    /// <summary>The calls of the CUDA driver.</summary>
    public readonly struct ScratchLaunchDriver : IScratchLaunchDriver
    {
        public static CUresult Allocate(out IntPtr scratch, IntPtr bytes, IntPtr stream) =>
            CudaDriverApi.cuMemAllocAsync(out scratch, bytes, stream);

        public static CUresult Launch(in CooperativeLaunch launch) => launch.Run();

        public static CUresult Free(IntPtr scratch, IntPtr stream) => CudaDriverApi.cuMemFreeAsync(scratch, stream);
    }

    public static CUresult MemHostAlloc(out IntPtr pointer, IntPtr bytes, uint flags)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            pointer = default;
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuMemHostAlloc(out pointer, bytes, flags);
        }
    }

    public static CUresult MemFreeHost(IntPtr pointer)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuMemFreeHost(pointer);
        }
    }

    public static CUresult StreamSynchronize(IntPtr stream)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuStreamSynchronize(stream);
        }
    }

    public static CUresult StreamQuery(IntPtr stream)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuStreamQuery(stream);
        }
    }

    public static CUresult EventQuery(IntPtr cudaEvent)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuEventQuery(cudaEvent);
        }
    }

    public static CUresult CtxSynchronize()
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuCtxSynchronize();
        }
    }

    public static CUresult GraphInstantiate(
        out IntPtr graphExec, IntPtr graph, IntPtr errorNode, IntPtr log, nuint logBytes)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            graphExec = default;
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuGraphInstantiate(out graphExec, graph, errorNode, log, logBytes);
        }
    }

    public static CUresult GraphExecDestroy(IntPtr graphExec)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuGraphExecDestroy(graphExec);
        }
    }

    public static CUresult ModuleUnload(IntPtr module)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuModuleUnload(module);
        }
    }
}
