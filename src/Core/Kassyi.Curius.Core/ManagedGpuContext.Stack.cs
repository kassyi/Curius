using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Core;

public static partial class ManagedGpuContext
{
    [ThreadStatic]
    private static ManagedStackThread? t_stackThread;

    /// <summary>
    /// Fails the calling GPU thread with <see cref="InsufficientExecutionStackException"/> when its stack has less room
    /// than .NET keeps for a call (<see cref="RuntimeHelpers.TryEnsureSufficientExecutionStack"/>). The first statement
    /// of a device function that can call itself: C# ends the process with <c>StackOverflowException</c> where the stack
    /// is gone, and Curius fails the call from the place of the function instead. For generated code only.
    /// </summary>
    /// <param name="memberName">The name of the function.</param>
    /// <param name="place">The place of the function in the user's source, <c>File.cu.cs(line,column)</c>.</param>
    /// <exception cref="InsufficientExecutionStackException">The stack of the calling thread is nearly used up.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void __curius_ensure_stack(string memberName, string place)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            ThrowStackExhausted(memberName, place);
        }
    }

    /// <summary>
    /// Does what <see cref="__curius_ensure_stack(string, string)"/> does for a function that uses
    /// <paramref name="reserveBytes"/> of stack before the next check, more than the room .NET keeps for a call. For
    /// generated code only.
    /// </summary>
    /// <param name="memberName">The name of the function.</param>
    /// <param name="place">The place of the function in the user's source, <c>File.cu.cs(line,column)</c>.</param>
    /// <param name="reserveBytes">The bytes of stack that the function uses until the next check.</param>
    /// <exception cref="InsufficientExecutionStackException">The stack of the calling thread is nearly used up.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void __curius_ensure_stack(string memberName, string place, long reserveBytes)
    {
        if (!HasStack(reserveBytes))
        {
            ThrowStackExhausted(memberName, place);
        }
    }

    // [WHY] .NET says only whether a fixed amount of stack is left (TryEnsureSufficientExecutionStack), so the bytes
    // are taken in steps smaller than that amount, with the question asked at the end of each. No step can run past the
    // end of the stack, and all of them are given back before the function runs
    [MethodImpl(MethodImplOptions.NoInlining)]
    [SkipLocalsInit]
    private static unsafe bool HasStack(long bytes)
    {
        const int StepBytes = 32 * 1024;
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return false;
        }

        if (bytes <= 0)
        {
            return true;
        }

        var step = stackalloc byte[StepBytes];
        // Written and read after the call, so that the step stays on the stack while the next ones run
        Volatile.Write(ref *step, 1);
        return HasStack(bytes - StepBytes) & (Volatile.Read(ref *step) == 1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowStackExhausted(string memberName, string place) =>
        throw new InsufficientExecutionStackException(
            $"Insufficient stack to continue executing the program. in {memberName} at {place}");

    /// <summary>
    /// Waits at a block barrier of the managed stack model until every running thread of the block has reached its
    /// barrier or finished. For generated code only.
    /// </summary>
    /// <param name="place">The place of the barrier in the user's source, <c>File.cu.cs(line,column)</c>.</param>
    /// <exception cref="InvalidOperationException">Called outside a managed stack launch.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void __curius_stack_block_barrier(string place)
    {
        if (t_stackThread is not { Launch: { } launch } self)
        {
            throw new InvalidOperationException(
                "Curius: a block barrier of the stack model was reached outside a managed launch");
        }

        self.WaitPlace = place;
        self.AtBlockBarrier = true;
        ManagedBaton.HandOverNext(self, launch);
        if (launch.Cancelled)
        {
            throw new ManagedLaunchCancelledException();
        }
    }

    /// <summary>
    /// Waits at a grid sync of the managed stack model until every block of the grid has reached the end of the phase.
    /// For generated code only.
    /// </summary>
    /// <param name="place">The place of the grid sync in the user's source, <c>File.cu.cs(line,column)</c>.</param>
    /// <exception cref="InvalidOperationException">
    /// Called outside a managed stack launch, or the launch is not <c>[GpuKernel(Cooperative = true)]</c>.
    /// </exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void __curius_stack_grid_barrier(string place)
    {
        if (t_stackThread is not { Launch: { } launch } self)
        {
            throw new InvalidOperationException(
                "Curius: a grid sync of the stack model was reached outside a managed launch");
        }

        if (!launch.Cooperative)
        {
            throw GridSyncInKernelThatIsNotCooperative(launch.KernelName);
        }

        self.WaitPlace = place;
        self.AtGridSync = true;
        ManagedBaton.HandOverNext(self, launch);
        if (launch.Cancelled)
        {
            throw new ManagedLaunchCancelledException();
        }
    }

    internal static void BindStackThread(ManagedStackThread self)
    {
        if (self.Launch?.State is not { } state)
        {
            throw new InvalidOperationException("Curius: a stack thread cannot run without a launch block state");
        }

        t_stackThread = self;
        t_blockState = state;
        SetThreadContext(self.Context);
        ResetTypeKeyScope();
    }

    internal static void UnbindStackThread()
    {
        ClearThreadContext();
        ResetTypeKeyScope();
        t_blockState = null;
        t_stackThread = null;
    }

    internal static ManagedBlockState ShareBlockState() => BlockState;

    // Gives the calling thread <state> as its block state and returns the one it had (null when it had none yet): a
    // launch that starts while another launch of the same thread waits keeps the outer launch's shared memory intact
    internal static ManagedBlockState? SwapBlockState(ManagedBlockState? state)
    {
        var previous = t_blockState;
        t_blockState = state;
        return previous;
    }
}
