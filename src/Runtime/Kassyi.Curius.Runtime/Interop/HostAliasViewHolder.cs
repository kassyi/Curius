using System.Runtime.ExceptionServices;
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
/// <c>Pin</c> threw gets here.
/// </remarks>
/// <typeparam name="T">The element type of the view.</typeparam>
internal sealed unsafe class HostAliasViewHolder<T> : IDisposable
{
    private readonly ManualResetEventSlim _held = new();
    private readonly ManualResetEventSlim _released = new();
    private readonly Thread _thread;
    private ExceptionDispatchInfo? _failure;
    private nint _address;

    /// <summary>Holds <paramref name="view"/>.</summary>
    /// <param name="view">The view, which is not empty.</param>
    /// <param name="address">The address of the first element of the view.</param>
    public HostAliasViewHolder(ReadOnlyMemory<T> view, out nint address)
    {
        _thread = new Thread(() => Hold(view)) { IsBackground = true, Name = "Curius view holder" };
        _thread.Start();
        _held.Wait();
        if (_failure is { } failure)
        {
            Dispose();
            failure.Throw();
        }

        address = _address;
    }

    /// <summary>Lets the memory go.</summary>
    public void Dispose()
    {
        _released.Set();
        _thread.Join();
        _held.Dispose();
        _released.Dispose();
    }

    private void Hold(ReadOnlyMemory<T> view)
    {
        try
        {
            fixed (T* start = &MemoryMarshal.GetReference(view.Span))
            {
                _address = (nint)start;
                _held.Set();
                _released.Wait();
            }
        }
        catch (Exception exception) when (!_held.IsSet)
        {
            // The owner gave no span: the launch reports it on its own thread
            _failure = ExceptionDispatchInfo.Capture(exception);
            _held.Set();
        }
    }
}
