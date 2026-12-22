using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// The address the kernel saw for the first element of each writable view (<c>Memory&lt;T&gt;</c>,
/// <c>ArraySegment&lt;T&gt;</c>) that a struct argument held, recorded before the launch. A view is a slice that no
/// array identity names, so it is keyed by the array or memory manager behind it, its start and its length, all of which
/// stay the same while the kernel runs, unlike the address of the memory.
/// </summary>
/// <remarks>
/// The copy-back of a view reads this record and not the address the kernel left in the struct: a kernel that sets the
/// struct to <see langword="default"/> or <see langword="null"/> clears that address, and the writes it made through the
/// view before would be lost.
/// </remarks>
internal sealed class LaunchViewRecords
{
    private readonly Dictionary<ViewKey, Entry> _views = [];

    /// <summary>Records that the kernel sees the first element of the view at <paramref name="data"/>.</summary>
    /// <param name="owner">The array or memory manager behind the view.</param>
    /// <param name="start">The start of the view in <paramref name="owner"/>.</param>
    /// <param name="length">The length of the view.</param>
    /// <param name="data">The address of the view's first element, or of the first element of its shadow.</param>
    public void Record(object owner, int start, int length, IntPtr data)
    {
        ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(_views, new ViewKey(owner, start, length),
            out var exists);
        if (!exists)
        {
            entry.First = data;
            return;
        }

        if (entry.First != data)
        {
            (entry.More ??= []).Add(data);
        }
    }

    /// <summary>
    /// Gets the address recorded for the view: <paramref name="preferred"/> when a holder recorded that address (two
    /// fields that hold one slice each get a region or a shadow of their own), otherwise the first one recorded.
    /// </summary>
    /// <param name="owner">The array or memory manager behind the view.</param>
    /// <param name="start">The start of the view in <paramref name="owner"/>.</param>
    /// <param name="length">The length of the view.</param>
    /// <param name="preferred">The address the field holds after the launch.</param>
    /// <param name="data">The address, or <see cref="IntPtr.Zero"/>.</param>
    /// <returns>Whether the launch recorded the view.</returns>
    public bool TryGet(object owner, int start, int length, IntPtr preferred, out IntPtr data)
    {
        if (!_views.TryGetValue(new ViewKey(owner, start, length), out var entry))
        {
            data = IntPtr.Zero;
            return false;
        }

        data = entry.First;
        if (preferred != IntPtr.Zero && entry.First != preferred && entry.More is { } more && more.Contains(preferred))
        {
            data = preferred;
        }

        return true;
    }

    /// <summary>Forgets every record.</summary>
    public void Clear() => _views.Clear();

    private struct Entry
    {
        public IntPtr First;
        public List<IntPtr>? More;
    }

    private readonly struct ViewKey(object owner, int start, int length) : IEquatable<ViewKey>
    {
        private readonly object _owner = owner;
        private readonly int _start = start;
        private readonly int _length = length;

        public bool Equals(ViewKey other) =>
            ReferenceEquals(_owner, other._owner) && _start == other._start && _length == other._length;

        public override bool Equals(object? obj) => obj is ViewKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(_owner), _start, _length);
    }
}
