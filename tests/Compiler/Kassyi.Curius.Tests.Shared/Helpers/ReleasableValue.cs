#nullable enable
namespace Kassyi.Curius.Tests.Shared.Helpers;

/// <summary>
/// A value that is created once and kept, until <see cref="Release"/> leaves it to the callers that hold it.
/// </summary>
/// <remarks>
/// A released value is returned again while anything still holds it, and a new one is created only after the garbage
/// collector has released it. A caller that compares what it got from two reads therefore never sees two values, also
/// when another thread releases the value between the reads.
/// </remarks>
/// <param name="factory">Creates the value; it runs under the lock of this object.</param>
/// <typeparam name="T">The value type.</typeparam>
public sealed class ReleasableValue<T>(Func<T> factory)
    where T : class
{
    private readonly WeakReference<T?> _released = new(null);
    private readonly Lock _lock = new();
    private T? _kept;

    /// <summary>
    /// Gets the value: the kept one, else the released one if it is still alive, else a new one that is kept.
    /// </summary>
    public T Value
    {
        get
        {
            lock (_lock)
            {
                // A released value is not kept again: a read by another test would undo the release
                return _kept ?? (_released.TryGetTarget(out var released) ? released : _kept = factory());
            }
        }
    }

    /// <summary>Stops keeping the value; the memory is free once no caller holds it.</summary>
    public void Release()
    {
        lock (_lock)
        {
            if (_kept is { } kept)
            {
                _released.SetTarget(kept);
                _kept = null;
            }
        }
    }
}
