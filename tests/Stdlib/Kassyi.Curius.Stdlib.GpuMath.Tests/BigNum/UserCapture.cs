#nullable enable
namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>A CUDA graph capture that a user of GpuMath runs on the workspace stream with the driver functions.</summary>
internal static class UserCapture
{
    /// <summary>Gets the state of the capture and the number of nodes that the graph of the user holds so far.</summary>
    public static (CUstreamCaptureStatus Status, int Nodes) State(IntPtr stream)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(stream, out var status));
        if (status != CUstreamCaptureStatus.Active)
        {
            return (status, 0);
        }

        CudaException.ThrowIfError(CudaDriverApi.cuStreamGetCaptureInfo(
            stream, out status, out _, out var graph, out _, IntPtr.Zero, out _));
        nuint nodes = 0;
        CudaException.ThrowIfError(CudaDriverApi.cuGraphGetNodes(graph, IntPtr.Zero, ref nodes));
        return (status, (int)nodes);
    }

    /// <summary>
    /// Runs <paramref name="body"/> while the workspace stream captures in <paramref name="mode"/> and returns the graph;
    /// an exception of <paramref name="body"/> passes through after the capture is ended.
    /// </summary>
    public static UserGraph Record(GpuWorkspace workspace, CUstreamCaptureMode mode, Action body)
    {
        var stream = workspace.Stream;
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, mode));
        var graph = IntPtr.Zero;
        try
        {
            body();
        }
        catch
        {
            _ = CudaDriverApi.cuStreamEndCapture(stream, out graph);
            using var context = workspace.ActivateContext();
            Destroy(graph);
            throw;
        }

        CudaException.ThrowIfError(CudaDriverApi.cuStreamEndCapture(stream, out graph));
        return new UserGraph(workspace, graph);
    }

    /// <inheritdoc cref="Record(GpuWorkspace, CUstreamCaptureMode, Action)"/>
    public static UserGraph Record(GpuWorkspace workspace, Action body) =>
        Record(workspace, CUstreamCaptureMode.Relaxed, body);

    // The driver functions that make or run a graph need a current context, which a thread that only calls GpuMath may
    // not have
    private static void Destroy(IntPtr graph)
    {
        if (graph != IntPtr.Zero)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuGraphDestroy(graph));
        }
    }

    /// <summary>A graph of the user, which GpuMath knows nothing about.</summary>
    public sealed class UserGraph : IDisposable
    {
        private readonly GpuWorkspace _workspace;
        private readonly IntPtr _graph;
        private readonly IntPtr _executable;

        public UserGraph(GpuWorkspace workspace, IntPtr graph)
        {
            _workspace = workspace;
            _graph = graph;
            using var context = workspace.ActivateContext();
            CudaException.ThrowIfError(
                CudaDriverApi.cuGraphInstantiate(out _executable, graph, IntPtr.Zero, IntPtr.Zero, 0));
        }

        /// <summary>Gets the driver handle that a launch takes.</summary>
        public IntPtr Executable => _executable;

        /// <summary>Launches the graph and waits for it.</summary>
        public void Launch()
        {
            using var context = _workspace.ActivateContext();
            CudaException.ThrowIfError(CudaDriverApi.cuGraphLaunch(_executable, _workspace.Stream));
            CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(_workspace.Stream));
        }

        public void Dispose()
        {
            using var context = _workspace.ActivateContext();
            CudaException.ThrowIfError(CudaDriverApi.cuGraphExecDestroy(_executable));
            Destroy(_graph);
        }
    }
}
