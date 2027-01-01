using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// Keeps the memory of a view at one address without <see cref="Memory{T}.Pin"/>, for a view whose
/// <c>MemoryManager&lt;T&gt;</c> cannot pin it: a thread of its own holds a <c>fixed</c> statement over the view until
/// <see cref="Dispose"/>.
/// </summary>
/// <remarks>
/// A launch compares such a view with its other arguments by address (<see cref="HostAliasHeldArrays"/>), and no handle
/// pins the memory behind a span of an unknown owner. Starting the thread costs far more than a pin, so only a view whose
/// <c>Pin</c> threw gets here. The thread runs no code of the owner: an owner may answer only the launching thread, give
/// each thread a buffer of its own, or take a lock that the launching thread holds.
/// </remarks>
/// <typeparam name="T">The element type of the view.</typeparam>
internal sealed unsafe class HostAliasViewHolder<T> : IDisposable
{
    private readonly ManualResetEventSlim _held = new();
    private readonly ManualResetEventSlim _released = new();
    private readonly Thread _thread;
    private nint _address;

    /// <summary>Holds <paramref name="view"/>.</summary>
    /// <param name="view">The view, which is not empty.</param>
    /// <param name="address">The address of the first element of the view.</param>
    public HostAliasViewHolder(ReadOnlyMemory<T> view, out nint address)
    {
        var span = view.Span;

        // The span stays in this frame until the thread holds its memory. The collector updates the reference in it when
        // it moves the memory, and the thread reads it from here, so it never holds an address that is out of date
        var source = (nint)Unsafe.AsPointer(ref span);
        _thread = new Thread(() => Hold(source)) { IsBackground = true, Name = "Curius view holder" };

        // Without the execution context: its change handlers are code of the caller
        _thread.UnsafeStart();
        FinishWait(_held.Wait);
        address = _address;
    }

    /// <summary>Lets the memory go.</summary>
    public void Dispose()
    {
        FinishWait(() =>
        {
            _released.Set();
            _thread.Join();
        });
        _held.Dispose();
        _released.Dispose();
    }

    // An interrupt must not end the frame that the other thread reads from, nor leave the views after this one held: the
    // wait starts again, and the interrupt is raised again afterwards
    private static void FinishWait(Action wait)
    {
        var interrupted = false;
        for (var waiting = true; waiting;)
        {
            try
            {
                wait();
                waiting = false;
            }
            catch (ThreadInterruptedException)
            {
                interrupted = true;
            }
        }

        if (interrupted)
        {
            Thread.CurrentThread.Interrupt();
        }
    }

    private void Hold(nint source)
    {
#pragma warning disable CS8500 // The pointer only pins the view and gives its address; no T is read through it
        fixed (T* start = &MemoryMarshal.GetReference(Unsafe.AsRef<ReadOnlySpan<T>>((void*)source)))
#pragma warning restore CS8500
        {
            _address = (nint)start;
            _held.Set();
            _released.Wait();
        }
    }
}
