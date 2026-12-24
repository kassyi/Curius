namespace Kassyi.Curius.Core;

// The C# execution of a kernel (KernelExecution.CSharp of Kassyi.Curius.Runtime): the runtime runs the kernel's own C#
// method once per GPU thread, one thread after another on the host thread that launches it, with the context of that
// thread set. An operation that waits for the other threads of the block or grid, or reads their values, has no meaning
// there: it throws, instead of returning at once (a barrier) or reading lanes that never run beside it.
public static partial class ManagedGpuContext
{
    /// <summary>Whether the current host thread runs the C# body of a kernel one GPU thread at a time.</summary>
    [field: ThreadStatic]
    internal static bool IsCSharpExecution { get; private set; }

    /// <summary>
    /// Whether that run is the managed path of a kernel that has no generated copy (its body names a file-local type),
    /// not <c>KernelExecution.CSharp</c>.
    /// </summary>
    [field: ThreadStatic]
    internal static bool RunsAsManagedFallback { get; private set; }

    /// <summary>
    /// Starts a C# execution on the current host thread with no thread context, block state or stack thread, and returns
    /// what the thread had: the launch can run inside another one, when a GPU thread of that one runs a static
    /// constructor that launches a kernel.
    /// </summary>
    /// <returns>What <see cref="EndCSharpExecution"/> gives back.</returns>
    internal static ManagedCSharpCaller BeginCSharpExecution()
    {
        var caller = new ManagedCSharpCaller(CaptureThreadState(), t_blockState, t_stackThread);
        RestoreThreadState(default);
        t_blockState = null;
        t_stackThread = null;
        return caller;
    }

    /// <summary>Sets the context of the GPU thread whose C# body the current host thread runs next.</summary>
    /// <param name="ctx">The coordinates of the GPU thread.</param>
    /// <param name="runsAsManagedFallback">Whether the managed path runs the kernel's C# method.</param>
    internal static void BeginCSharpThread(in GpuThreadContext ctx, bool runsAsManagedFallback = false)
    {
        SetThreadContext(ctx);
        IsCSharpExecution = true;
        RunsAsManagedFallback = runsAsManagedFallback;
    }

    /// <summary>
    /// Gives the current host thread back what it had before a C# execution, after the last GPU thread, also when one of
    /// them threw.
    /// </summary>
    /// <param name="caller">What <see cref="BeginCSharpExecution"/> returned.</param>
    internal static void EndCSharpExecution(in ManagedCSharpCaller caller)
    {
        RestoreThreadState(caller.Thread);
        t_blockState = caller.BlockState;
        t_stackThread = caller.StackThread;
    }

    /// <summary>
    /// Throws <see cref="CSharpExecutionUnsupportedException"/> when the current host thread runs a kernel as C# one GPU
    /// thread at a time, which <paramref name="construct"/> cannot take part in: no other thread of its block or grid
    /// runs beside it, so an operation that waits for them or reads their values has no meaning there.
    /// </summary>
    /// <param name="construct">The operation, as the user writes it (<c>Gpu.SyncThreads()</c>).</param>
    /// <exception cref="CSharpExecutionUnsupportedException">The current host thread runs a kernel as C#.</exception>
    /// <remarks>
    /// [WHY] Not <see cref="GpuOnlyException"/>: the operation runs on the host in a managed launch, and a member is
    /// GPU-only exactly when it throws that exception outside one (<c>GpuOnlyMembers</c> of the compiler).
    /// </remarks>
    internal static void ThrowIfCSharpExecution(string construct)
    {
        if (IsCSharpExecution)
        {
            throw new CSharpExecutionUnsupportedException(RunsAsManagedFallback
                ? $"Curius: {construct} cannot run on the managed path of this kernel: its body names a file-local type, " +
                  "which no generated copy can name, so the managed path runs the C# body of the kernel one GPU " +
                  "thread at a time, and no other thread of the block or grid runs beside it. Launch the kernel " +
                  "under KernelExecution.Default, or declare the type without 'file'."
                : $"Curius: {construct} cannot run in a kernel launched under KernelExecution.CSharp, which runs the " +
                  "C# body of the kernel one GPU thread at a time, so no other thread of the block or grid runs " +
                  "beside it. Launch the kernel under KernelExecution.Default or KernelExecution.Managed.");
        }
    }
}
