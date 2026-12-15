namespace Kassyi.Curius.Runtime.Aot;

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using Kassyi.Curius.Runtime.Interop;

/// <summary>
/// For each CUDA context, the kernel that was last submitted through a generated CUDA launcher and reaches a device
/// function that can call itself, kept to explain the fault of a thread that ran out of stack.
/// </summary>
/// <remarks>
/// A CUDA thread has a stack of the size <c>CU_LIMIT_STACK_SIZE</c> of its context, which the driver raises for a launch that needs more and does not lower again.
/// A recursion that needs more writes below it and faults with <c>CUDA_ERROR_ILLEGAL_ADDRESS</c>, which comes with no
/// error record of Curius and ends every launch of the context. The release build has no instruction for the check (the
/// CPU paths and the checked build report the place of the function), so the exception of that fault names the kernel
/// that may have caused it. A kernel that does not recurse does not note itself: the note names the last kernel that
/// does, whichever kernel faulted, and the message says so. Each CUDA context keeps its own note, made only after the
/// driver accepted the launch, so a fault names neither a launch the driver rejected nor a kernel of another context,
/// and a launch in one context does not replace the note of another; destroying a context through
/// <see cref="GpuKernelLoader.DestroyContext"/> drops its note. The note follows submissions through the generated
/// launcher, not executions: a launch captured into a CUDA graph is noted when it is captured, and a replay of the graph
/// does not go through the launcher and notes nothing. The message calls it a submission for that reason. The note is
/// written after the driver call returns and is not ordered with it, so when two threads launch into the same context
/// at once, the note kept is the one written last, which need not be the launch the driver accepted last.
/// </remarks>
public static class RecursiveLaunchNote
{
    private static readonly Lock s_gate = new();

    // The note of each context, keyed by its handle; read and written under s_gate
    private static readonly Dictionary<IntPtr, RecursionNote> s_notes = [];

    /// <summary>
    /// Notes that the kernel of <paramref name="note"/> was launched in the CUDA context current on this thread. The
    /// generated launcher calls it after the driver accepted the launch, makes the note once and hands over the same
    /// object at every launch, so a launch allocates nothing. For generated code only.
    /// </summary>
    /// <param name="note">The kernel and the device functions of it that can call themselves.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void Launched(RecursionNote note) => Launched(CurrentContext(), note);

    /// <summary>Notes that the kernel of <paramref name="note"/> was launched in <paramref name="context"/>.</summary>
    internal static void Launched(IntPtr context, RecursionNote note)
    {
        // [WHY] Without a context the fault cannot be matched with the launch, so nothing is noted
        if (context == IntPtr.Zero)
        {
            return;
        }

        lock (s_gate)
        {
            s_notes[context] = note;
        }
    }

    /// <summary>
    /// The message of the exception for the kernel fault <paramref name="result"/> that comes with no error record of
    /// Curius, or <see langword="null"/> when the fault is not one a recursion causes or no kernel with recursion was
    /// launched in the CUDA context current on this thread.
    /// </summary>
    internal static string? DescribeFault(CUresult result, string? fallbackMessage)
    {
        // Only an illegal address (700) is what a thread that runs past its stack faults with; the context is not asked
        // for any other result
        return (int)result != 700 ? null : DescribeFault(result, fallbackMessage, CurrentContext());
    }

    /// <summary>
    /// The message of the exception for the kernel fault <paramref name="result"/> raised in <paramref name="context"/>,
    /// or <see langword="null"/> when the fault is not one a recursion causes or no kernel with recursion was launched in
    /// that context.
    /// </summary>
    internal static string? DescribeFault(CUresult result, string? fallbackMessage, IntPtr context)
    {
        if ((int)result != 700 || context == IntPtr.Zero)
        {
            return null;
        }

        RecursionNote? note;
        lock (s_gate)
        {
            note = s_notes.GetValueOrDefault(context);
        }

        if (note == null)
        {
            return null;
        }

        return $"{fallbackMessage ?? $"CUDA Error: {result}"}. The last kernel submitted to this context through its " +
               $"generated launcher that reaches recursion is '{note.Kernel}' ({note.Recursion}); a CUDA graph replay " +
               "is not tracked. A thread whose recursion needs more stack than the stack limit of " +
               "the context (CU_LIMIT_STACK_SIZE, which the driver may have raised for an earlier launch) faults " +
               "with this error, which may be the cause here. The context cannot be used after this error.";
    }

    /// <summary>
    /// Drops the note of <paramref name="context"/>, which is about to be destroyed, so that a context that later gets
    /// the same handle does not inherit it.
    /// </summary>
    internal static void ForgetContext(IntPtr context)
    {
        lock (s_gate)
        {
            s_notes.Remove(context);
        }
    }

    /// <summary>Forgets the notes of every context; for tests.</summary>
    internal static void Reset()
    {
        lock (s_gate)
        {
            s_notes.Clear();
        }
    }

    // The context current on this thread, or IntPtr.Zero when the driver reports none or fails
    private static IntPtr CurrentContext() =>
        CudaDriverApi.cuCtxGetCurrent(out var context) == CUresult.CudaSuccess ? context : IntPtr.Zero;
}
