namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// The driver calls that the driver refuses as potentially unsafe while a stream is captured in global or thread-local
/// mode, each made in relaxed capture mode (<see cref="RelaxedCaptureMode"/>).
/// </summary>
/// <remarks>
/// <para>
/// Every call that Curius makes for itself (allocation, release, a wait for its own stream, the instantiation of a
/// graph) goes through here, so that a capture of the user on another stream, thread or workspace is neither
/// invalidated nor, for a context of <c>cuCtxCreate</c>, ended by an access violation of the driver. A call of the user
/// to <see cref="CudaDriverApi"/> is not changed.
/// </para>
/// <para>
/// Two kinds of calls are not covered. The first load of a module while another stream captures still uses
/// legacy-stream calls and invalidates that capture. The launch methods that Curius generates for kernels call the
/// driver directly: in a Release build every launch method that is not the device pointer form calls
/// <c>cuStreamSynchronize</c>, and one with array arguments, a returned value or an <c>AsParallel()</c> aggregate also
/// calls <c>cuMemAllocAsync</c> and <c>cuMemFreeAsync</c>. The call-site test cannot see these calls because it scans
/// only the text of <c>src/Runtime</c> and <c>src/Stdlib</c>.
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

    public static CUresult EventSynchronize(IntPtr @event)
    {
        var entered = RelaxedCaptureMode.TryEnter(out var relaxed);
        if (entered != CUresult.CudaSuccess)
        {
            return entered;
        }

        using (relaxed)
        {
            return CudaDriverApi.cuEventSynchronize(@event);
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
