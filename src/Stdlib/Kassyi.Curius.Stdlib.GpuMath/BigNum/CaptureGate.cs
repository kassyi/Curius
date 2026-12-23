#pragma warning disable RS0030 // Banned API: the gate itself: the only code that may see the stream of the workspace

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// The one place that hands out a workspace stream to the code of GpuMath, and that lets host memory enter or leave a
/// stream. Every decision has the same form: when the driver confirms that the user is not capturing the workspace
/// stream, the work runs on that stream; in every other case (a capture, an invalidated capture, a failed query) it goes
/// only to the stream of an open record, and is refused without one.
/// </summary>
/// <remarks>
/// <para>
/// <b>The record:</b> an operation called while the user captures is recorded on a stream of its own
/// (<see cref="UserCaptureRecord"/>), and its graph is added to the graph of the user as one child node when it
/// succeeds. An operation that turns out to need a value of the device or a copy from host memory throws in the middle;
/// the record is dropped, and the graph of the user has no node of it and keeps capturing.
/// </para>
/// <para>
/// <b>Forgetting <c>Run</c> is safe:</b> a member that enqueues work outside <see cref="Run{T1}"/> is refused during a
/// capture instead of leaving part of its work in the graph of the user. The direct use of a stream or of a driver
/// function that takes one is an error in this project (BannedSymbols.txt).
/// </para>
/// <para>
/// <b>Host state:</b> dropping a record undoes only device work. A cache that marks device contents as ready must do so
/// after an upload (<see cref="ThrowIfCannotUpload"/> refuses it inside a record) or a host read, never after a kernel
/// launch alone.
/// </para>
/// </remarks>
internal static class CaptureGate
{
    // The workspace whose operation this thread runs after the driver confirmed that its stream is not capturing
    [ThreadStatic]
    private static DefaultGpuMemoryManager? t_direct;

    // The name of the outermost operation this thread runs, for the message of a refusal
    [ThreadStatic]
    private static string? t_operation;

    // The operation of this thread that has not met its workspace yet (RunOnFirstWorkspace)
    [ThreadStatic]
    private static LateOperation? t_late;

    /// <summary>Gets the stream that the calling thread enqueues the work of an operation on.</summary>
    /// <exception cref="NotSupportedException">
    /// The user captures the workspace stream, and no record of an operation is open on this thread.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The workspace has been disposed.</exception>
    public static IntPtr Take(DefaultGpuMemoryManager manager)
    {
        manager.ThrowIfDisposed();
        return TakeForManager(manager);
    }

    /// <summary>
    /// <see cref="Take"/> for the manager itself, which clears and frees its buffers also while it is being disposed: the
    /// workspace destroys the stream only after that.
    /// </summary>
    public static IntPtr TakeForManager(DefaultGpuMemoryManager manager)
    {
        if (IsOpen(manager) || IsConfirmedIdle(manager))
        {
            return manager.Sessions.CurrentStream;
        }
        else
        {
            throw new NotSupportedException(
                "The workspace stream is capturing a CUDA graph, and this operation cannot be recorded into it. " +
                "Call it outside the capture.");
        }
    }

    /// <summary>
    /// Gets whether the work of the calling thread on <paramref name="workspace"/> runs at once: no capture of the user and
    /// none of GpuMath records it.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The workspace has been disposed.</exception>
    public static bool RunsDirectly(GpuWorkspace workspace)
    {
        var manager = ManagerOf(workspace);
        manager.ThrowIfDisposed();
        return RunsDirectly(manager);
    }

    /// <summary>
    /// <see cref="RunsDirectly(GpuWorkspace)"/> for the manager itself, which also asks while it is being disposed: the
    /// workspace destroys the stream only after that.
    /// </summary>
    public static bool RunsDirectly(DefaultGpuMemoryManager manager) =>
        manager.Sessions.Current is null && (ReferenceEquals(t_direct, manager) || IsConfirmedIdle(manager));

    /// <summary>
    /// Lets the host wait for <paramref name="stream"/>, which every read of a value from the device does. Called before
    /// the copy is enqueued.
    /// </summary>
    /// <exception cref="NotSupportedException">The stream is capturing a CUDA graph, or cannot be asked.</exception>
    public static void ThrowIfCannotRead(IntPtr stream)
    {
        if (!RunsDirectly(stream))
        {
            throw new NotSupportedException(
                $"{t_operation ?? "The operation"} waits for a value that is read from the device, which a CUDA " +
                "graph capture cannot record: the graph would replay the choice made for the value of the capture. " +
                "Call it outside the capture.");
        }
    }

    /// <summary>
    /// Lets host memory be copied to the device. A graph keeps the address of the host memory and not its words, so a
    /// capture would read whatever the memory holds at every launch.
    /// </summary>
    /// <exception cref="NotSupportedException">The stream is capturing a CUDA graph, or cannot be asked.</exception>
    public static void ThrowIfCannotUpload(IntPtr stream)
    {
        if (!RunsDirectly(stream))
        {
            throw new NotSupportedException(
                $"{t_operation ?? "The operation"} copies host memory to the device, which a CUDA graph capture cannot " +
                "record: the graph would read that memory again at every launch. Call it outside the capture.");
        }
    }

    /// <summary>
    /// Lets a graph be launched on <paramref name="stream"/>. The driver refuses the launch on a stream that captures, and
    /// invalidates the capture as well.
    /// </summary>
    /// <exception cref="NotSupportedException">The stream is capturing a CUDA graph, or cannot be asked.</exception>
    public static void ThrowIfCannotLaunchGraph(IntPtr stream)
    {
        if (!RunsDirectly(stream))
        {
            throw new NotSupportedException(
                "A graph cannot be launched on a stream that is capturing a CUDA graph. Launch it outside the capture.");
        }
    }

    /// <summary>
    /// Refuses an operation that has a graph or a wait of its own and can therefore never be part of a capture.
    /// </summary>
    /// <param name="workspace">The workspace the operation runs on.</param>
    /// <param name="what">The operation and what it does, as the subject and verb of the message.</param>
    /// <exception cref="NotSupportedException">The workspace stream is capturing a CUDA graph.</exception>
    public static void ThrowIfNotDirect(GpuWorkspace workspace, string what)
    {
        if (!RunsDirectly(workspace))
        {
            throw new NotSupportedException(
                $"{what}, which a CUDA graph capture of the workspace stream cannot record. " +
                "Call it outside the capture.");
        }
    }

    // The body of a ref struct, which no delegate of the base library takes by reference
    public delegate TResult RefOperation<TState, in T1, out TResult>(scoped ref TState state, T1 arg1)
        where TState : allows ref struct
        where TResult : allows ref struct;

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static TResult Run<TState, T1, TResult>(GpuWorkspace workspace, scoped ref TState state, T1 arg1,
        RefOperation<TState, T1, TResult> operation, [CallerMemberName] string name = "")
        where TState : allows ref struct
        where TResult : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        var result = operation(ref state, arg1);
        scope.Commit();
        return result;
    }

    /// <summary>
    /// <see cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/> for the memory manager itself: an allocation clears its
    /// buffer on the stream.
    /// </summary>
    public static TResult Run<T1, TResult>(DefaultGpuMemoryManager manager, T1 arg1,
        Func<DefaultGpuMemoryManager, T1, TResult> operation, string name)
    {
        using var scope = Open(manager, name);
        var result = operation(manager, arg1);
        scope.Commit();
        return result;
    }

    /// <summary>
    /// Runs one operation of the library on <paramref name="workspace"/>: every public member that enqueues work or reads
    /// the device calls its body through here. Only the outermost call decides; an operation inside another one belongs to
    /// it. While the user captures the workspace stream, the work of the operation reaches the graph of the user as one
    /// child graph when <paramref name="operation"/> returns, and not at all when it throws.
    /// </summary>
    /// <param name="workspace">The workspace the operation runs on.</param>
    /// <param name="arg1">The first argument of <paramref name="operation"/>; the further ones follow it.</param>
    /// <param name="operation">The body: a static method or lambda, so that no closure is allocated.</param>
    /// <param name="name">The name that a refusal gives the operation; by default the calling member.</param>
    /// <exception cref="NotSupportedException">
    /// The user captures the stream and the operation reads from the device or copies from host memory.
    /// </exception>
    public static void Run<T1>(GpuWorkspace workspace, T1 arg1, Action<T1> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        operation(arg1);
        scope.Commit();
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static TResult Run<T1, TResult>(GpuWorkspace workspace, T1 arg1, Func<T1, TResult> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where TResult : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        var result = operation(arg1);
        scope.Commit();
        return result;
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static void Run<T1, T2>(GpuWorkspace workspace, T1 arg1, T2 arg2, Action<T1, T2> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        operation(arg1, arg2);
        scope.Commit();
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static TResult Run<T1, T2, TResult>(GpuWorkspace workspace, T1 arg1, T2 arg2,
        Func<T1, T2, TResult> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where TResult : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        var result = operation(arg1, arg2);
        scope.Commit();
        return result;
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static void Run<T1, T2, T3>(GpuWorkspace workspace, T1 arg1, T2 arg2, T3 arg3, Action<T1, T2, T3> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        operation(arg1, arg2, arg3);
        scope.Commit();
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static TResult Run<T1, T2, T3, TResult>(GpuWorkspace workspace, T1 arg1, T2 arg2, T3 arg3,
        Func<T1, T2, T3, TResult> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where TResult : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        var result = operation(arg1, arg2, arg3);
        scope.Commit();
        return result;
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static void Run<T1, T2, T3, T4>(GpuWorkspace workspace, T1 arg1, T2 arg2, T3 arg3, T4 arg4,
        Action<T1, T2, T3, T4> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where T4 : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        operation(arg1, arg2, arg3, arg4);
        scope.Commit();
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static TResult Run<T1, T2, T3, T4, TResult>(GpuWorkspace workspace, T1 arg1, T2 arg2, T3 arg3, T4 arg4,
        Func<T1, T2, T3, T4, TResult> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where T4 : allows ref struct
        where TResult : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        var result = operation(arg1, arg2, arg3, arg4);
        scope.Commit();
        return result;
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static void Run<T1, T2, T3, T4, T5>(GpuWorkspace workspace, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5,
        Action<T1, T2, T3, T4, T5> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where T4 : allows ref struct
        where T5 : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        operation(arg1, arg2, arg3, arg4, arg5);
        scope.Commit();
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static TResult Run<T1, T2, T3, T4, T5, TResult>(GpuWorkspace workspace,
        T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5,
        Func<T1, T2, T3, T4, T5, TResult> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where T4 : allows ref struct
        where T5 : allows ref struct
        where TResult : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        var result = operation(arg1, arg2, arg3, arg4, arg5);
        scope.Commit();
        return result;
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static void Run<T1, T2, T3, T4, T5, T6>(GpuWorkspace workspace,
        T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6,
        Action<T1, T2, T3, T4, T5, T6> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where T4 : allows ref struct
        where T5 : allows ref struct
        where T6 : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        operation(arg1, arg2, arg3, arg4, arg5, arg6);
        scope.Commit();
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static TResult Run<T1, T2, T3, T4, T5, T6, TResult>(GpuWorkspace workspace,
        T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6,
        Func<T1, T2, T3, T4, T5, T6, TResult> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where T4 : allows ref struct
        where T5 : allows ref struct
        where T6 : allows ref struct
        where TResult : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        var result = operation(arg1, arg2, arg3, arg4, arg5, arg6);
        scope.Commit();
        return result;
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static void Run<T1, T2, T3, T4, T5, T6, T7>(GpuWorkspace workspace,
        T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7,
        Action<T1, T2, T3, T4, T5, T6, T7> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where T4 : allows ref struct
        where T5 : allows ref struct
        where T6 : allows ref struct
        where T7 : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        operation(arg1, arg2, arg3, arg4, arg5, arg6, arg7);
        scope.Commit();
    }

    /// <inheritdoc cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/>
    public static TResult Run<T1, T2, T3, T4, T5, T6, T7, TResult>(GpuWorkspace workspace,
        T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7,
        Func<T1, T2, T3, T4, T5, T6, T7, TResult> operation,
        [CallerMemberName] string name = "")
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where T4 : allows ref struct
        where T5 : allows ref struct
        where T6 : allows ref struct
        where T7 : allows ref struct
        where TResult : allows ref struct
    {
        using var scope = Open(ManagerOf(workspace), name);
        var result = operation(arg1, arg2, arg3, arg4, arg5, arg6, arg7);
        scope.Commit();
        return result;
    }

    /// <summary>
    /// <see cref="Run{T1}(GpuWorkspace, T1, Action{T1}, string)"/> for a body that learns its workspace while it runs, such
    /// as a reduction over a sequence whose elements are computed one by one: the operation starts on the workspace of the
    /// first operation inside it, before that one enqueues anything.
    /// </summary>
    public static TResult RunOnFirstWorkspace<T1, T2, T3, TResult>(T1 arg1, T2 arg2, T3 arg3,
        Func<T1, T2, T3, TResult> operation, string name)
        where T1 : allows ref struct
        where T2 : allows ref struct
        where T3 : allows ref struct
        where TResult : allows ref struct
    {
        using var late = new LateOperation(name, t_late);
        t_late = late;
        var result = operation(arg1, arg2, arg3);
        late.Commit();
        return result;
    }

    private static Scope Open(DefaultGpuMemoryManager manager, string name)
    {
        // Before the driver is asked: a destroyed stream or context ends the process there
        manager.ThrowIfDisposed();
        t_late?.Start(manager);
        var (direct, operation) = (t_direct, t_operation);
        if (IsOpen(manager) || IsConfirmedIdle(manager))
        {
            t_direct = manager;
            t_operation ??= name;
            return new Scope(direct, operation, null);
        }
        else
        {
            var record = UserCaptureRecord.Begin(manager);
            t_operation ??= name;
            return new Scope(direct, operation, record);
        }
    }

    // Whether an operation or a capture of GpuMath that this thread runs already decided where the work goes
    private static bool IsOpen(DefaultGpuMemoryManager manager) =>
        ReferenceEquals(t_direct, manager) || manager.Sessions.Current is not null;

    /// <summary>
    /// <see cref="RunsDirectly(GpuWorkspace)"/> for a caller that has only the stream, which may be one of the user.
    /// </summary>
    public static bool RunsDirectly(IntPtr stream) =>
        (t_direct is { } manager && manager.WorkspaceStream == stream && manager.Sessions.Current is null) ||
        IsConfirmedIdle(stream, IntPtr.Zero);

    private static bool IsConfirmedIdle(DefaultGpuMemoryManager manager) =>
        IsConfirmedIdle(manager.WorkspaceStream, manager.Context);

    // Only a successful query that says None counts. The null stream cannot capture, and the CPU fallback has no stream.
    private static bool IsConfirmedIdle(IntPtr stream, IntPtr context)
    {
        if (stream == IntPtr.Zero || GpuKernelLoader.IsCpuFallbackMode)
        {
            return true;
        }

        // The calling thread may have no current context, which the query needs
        using var scope = new GpuKernelLoader.CudaContextScope(context);
        return CudaDriverApi.cuStreamIsCapturing(stream, out var status) == CUresult.CudaSuccess &&
               status == CUstreamCaptureStatus.None;
    }

    private static DefaultGpuMemoryManager ManagerOf(GpuWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        return (DefaultGpuMemoryManager)workspace.MemoryManager;
    }

    // An open operation. Commit is called when its body has returned; without it, Dispose drops the record.
    private readonly struct Scope(
        DefaultGpuMemoryManager? direct, string? operation, UserCaptureRecord? record) : IDisposable
    {
        private readonly DefaultGpuMemoryManager? _direct = direct;
        private readonly string? _operation = operation;

        public void Commit() => record?.AddToUserGraph();

        public void Dispose()
        {
            t_direct = _direct;
            t_operation = _operation;
            record?.Dispose();
        }
    }

    // An operation whose scope opens with the first operation inside it. It is a part of the late operation around it, if
    // there is one: Open starts that one first.
    private sealed class LateOperation(string name, LateOperation? outer) : IDisposable
    {
        private Scope? _scope;

        public void Start(DefaultGpuMemoryManager manager)
        {
            t_late = outer;
            _scope = Open(manager, name);
        }

        public void Commit() => _scope?.Commit();

        public void Dispose()
        {
            // Once started, neither this operation nor the one around it waits for a workspace any more
            if (ReferenceEquals(t_late, this))
            {
                t_late = outer;
            }

            _scope?.Dispose();
        }
    }
}
