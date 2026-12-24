using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// Pins the memory of an array-like struct field that is not an array (<c>Memory&lt;T&gt;</c>,
/// <c>ReadOnlyMemory&lt;T&gt;</c>, <c>ArraySegment&lt;T&gt;</c>, <c>ImmutableArray&lt;T&gt;</c>) for the CPU
/// launch, which passes the address of the view's first element to the native kernel (#1267).
/// </summary>
/// <remarks>
/// The launcher releases every handle it records with <see cref="Free"/> after the launch. A view over an array or a
/// string pins that object; a view over memory a <c>MemoryManager&lt;T&gt;</c> owns keeps the manager's
/// <c>MemoryHandle</c> in a holder, and a view that its manager cannot pin is held by a
/// <see cref="HostAliasViewHolder{T}"/>.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class HostArrayViews
{
    /// <summary>
    /// The address of the first element of <paramref name="memory"/>, pinned until the launcher frees the handle it
    /// adds to <paramref name="handles"/>; <see cref="IntPtr.Zero"/> for a view over no memory (<c>default</c>).
    /// </summary>
    /// <param name="memory">The view.</param>
    /// <param name="handles">The handles that the launcher frees after the launch.</param>
    /// <typeparam name="T">The element type.</typeparam>
    /// <returns>The address of the view's first element, also for an empty view over an array.</returns>
    public static unsafe IntPtr Pin<T>(ReadOnlyMemory<T> memory, List<IntPtr> handles)
    {
        ArgumentNullException.ThrowIfNull(handles);

        // [WHY] A default view has no memory; TryGetArray would answer with the shared empty array, which the device
        // would read as an empty array instead of a null one
        if (ArrayPinning.IsNull(memory.Span))
        {
            return IntPtr.Zero;
        }

        // A view in a group with converted elements is the group's buffer (HostAliasHeldArrays.AddStagedRegions)
        if (handles is HostArrayRegions regions && regions.TryGetViewRegion(memory.Span, out var shared))
        {
            return shared;
        }

        if (MemoryMarshal.TryGetArray(memory, out var segment))
        {
            return segment.Array is null
                ? IntPtr.Zero
                : PinObject(segment.Array, segment.Offset, Unsafe.SizeOf<T>(), handles);
        }

        if (typeof(T) == typeof(char) &&
            MemoryMarshal.TryGetString(Unsafe.As<ReadOnlyMemory<T>, ReadOnlyMemory<char>>(ref memory), out var text,
                out var start, out _))
        {
            var handle = GCHandle.Alloc(text, GCHandleType.Pinned);
            handles.Add(GCHandle.ToIntPtr(handle));
            return handle.AddrOfPinnedObject() + (start * sizeof(char));
        }

        IDisposable pin;
        nint address;
        try
        {
            var pinned = memory.Pin();
            pin = pinned;
            address = (nint)pinned.Pointer;
        }
        catch (Exception)
        {
            // Managed code can use the view without Pin, so whatever the owner throws, the memory is held another way; an
            // owner that gives no span throws again there
            pin = new HostAliasViewHolder<T>(memory, out address);
        }

        handles.Add(GCHandle.ToIntPtr(GCHandle.Alloc(new PinnedMemory(pin))));
        return address;
    }

    /// <summary>
    /// Frees the handles that a launch recorded, and lets go of the memory that its views held through a
    /// <c>MemoryManager&lt;T&gt;</c>.
    /// </summary>
    /// <param name="handles">The handles, or <see langword="null"/> for a launch that recorded none.</param>
    public static void Free(List<IntPtr>? handles)
    {
        if (handles is null)
        {
            return;
        }

        // Every handle is freed before an owner's Unpin runs, which may throw
        List<PinnedMemory>? held = null;
        foreach (var value in handles)
        {
            var handle = GCHandle.FromIntPtr(value);
            if (handle.Target is PinnedMemory memory)
            {
                (held ??= []).Add(memory);
            }

            handle.Free();
        }

        if (held is not null)
        {
            ExceptionDispatchInfo? error = null;
            Release(held, ref error);
            error?.Throw();
        }
    }

    /// <summary>
    /// Lets go of every pin, also after one whose owner throws, whose exception the caller throws at the end.
    /// </summary>
    /// <param name="pins">The pins.</param>
    /// <param name="error">The first exception of the launch's owners.</param>
    /// <typeparam name="TPin">The type of the pins.</typeparam>
    internal static void Release<TPin>(List<TPin> pins, ref ExceptionDispatchInfo? error) where TPin : IDisposable
    {
        foreach (var pin in pins)
        {
            try
            {
                pin.Dispose();
            }
            catch (Exception exception)
            {
                error ??= ExceptionDispatchInfo.Capture(exception);
            }
        }
    }

    private static IntPtr PinObject(Array array, int offset, int elementSize, List<IntPtr> handles)
    {
        var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
        handles.Add(GCHandle.ToIntPtr(handle));
        return handle.AddrOfPinnedObject() + (offset * elementSize);
    }

    // Keeps the memory of a view that a MemoryManager owns until Free
    private sealed class PinnedMemory(IDisposable pin) : IDisposable
    {
        public void Dispose() => pin.Dispose();
    }
}
