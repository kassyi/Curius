namespace Kassyi.Curius.Runtime.Aot;

using System;
using System.ComponentModel;
using System.Threading;
using Kassyi.Curius.Runtime.Interop;

/// <summary>
/// The kernel that last launched through a generated CUDA launcher and reaches a device function that can call itself,
/// kept to explain the fault of a thread that ran out of stack.
/// </summary>
/// <remarks>
/// A CUDA thread has a stack of the size <c>CU_LIMIT_STACK_SIZE</c> of its context, which the driver raises for a launch that needs more and does not lower again.
/// A recursion that needs more writes below it and faults with <c>CUDA_ERROR_ILLEGAL_ADDRESS</c>, which comes with no
/// error record of Curius and ends every launch of the context. The release build has no instruction for the check (the
/// CPU paths and the checked build report the place of the function), so the exception of that fault names the kernel
/// that may have caused it. A kernel that does not recurse does not note itself: the note names the last kernel that
/// does, whichever kernel faulted, and the message says so. The note is kept for the CUDA context the kernel was
/// launched in and only after the driver accepted the launch, so a fault names neither a launch the driver rejected nor
/// a kernel of another context; destroying a context through <see cref="GpuKernelLoader.DestroyContext"/> drops it.
/// </remarks>
public static class RecursiveLaunchNote
{
    private static readonly Lock s_gate = new();

    // The context of the noted launch (IntPtr.Zero: none) and its note, written together under s_gate
    private static IntPtr s_context;
    private static RecursionNote? s_last;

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
            s_context = context;
            s_last = note;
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
    /// or <see langword="null"/> when the fault is not one a recursion causes or the last kernel with recursion was not
    /// launched in that context.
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
            note = s_context == context ? s_last : null;
        }

        if (note == null)
        {
            return null;
        }

        return $"{fallbackMessage ?? $"CUDA Error: {result}"}. The last kernel launched that reaches recursion is " +
               $"'{note.Kernel}' ({note.Recursion}). A thread whose recursion needs more stack than the stack limit of " +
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
            if (s_context == context)
            {
                s_context = IntPtr.Zero;
                s_last = null;
            }
        }
    }

    /// <summary>Forgets the kernel noted last; for tests.</summary>
    internal static void Reset()
    {
        lock (s_gate)
        {
            s_context = IntPtr.Zero;
            s_last = null;
        }
    }

    // The context current on this thread, or IntPtr.Zero when the driver reports none or fails
    private static IntPtr CurrentContext() =>
        CudaDriverApi.cuCtxGetCurrent(out var context) == CUresult.CudaSuccess ? context : IntPtr.Zero;
}
