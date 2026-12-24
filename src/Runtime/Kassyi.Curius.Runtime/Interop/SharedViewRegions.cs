using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// The memory that a group of overlapping arguments (<see cref="HostAliasGroups"/>) gave each view that a struct field
/// holds, keyed by the pinned host address and the byte length of the view: a view is a slice that no array identity
/// names. <see cref="HostAliasHeldArrays"/> keeps the views pinned while the launcher asks.
/// </summary>
internal sealed class SharedViewRegions
{
    private readonly List<(IntPtr HostAddress, nint ByteLength, IntPtr Region)> _views = [];

    /// <summary>Records the address of the view's first element in the memory of its group.</summary>
    /// <param name="hostAddress">The pinned start address of the view.</param>
    /// <param name="byteLength">The length of the view in bytes.</param>
    /// <param name="region">The address that the kernel sees for the view's first element.</param>
    public void Add(IntPtr hostAddress, nint byteLength, IntPtr region)
    {
        var entry = (hostAddress, byteLength, region);
        if (!_views.Contains(entry))
        {
            _views.Add(entry);
        }
    }

    /// <summary>Gets the address recorded for <paramref name="view"/>.</summary>
    /// <param name="view">The view's span, pinned during the lookup.</param>
    /// <param name="region">The address, or <see cref="IntPtr.Zero"/>.</param>
    /// <typeparam name="T">The element type of the view.</typeparam>
    /// <returns>Whether <paramref name="view"/> is recorded.</returns>
    public unsafe bool TryGet<T>(ReadOnlySpan<T> view, out IntPtr region)
    {
        if (!view.IsEmpty)
        {
            fixed (byte* start = &Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(view)))
            {
                var byteLength = (nint)view.Length * Unsafe.SizeOf<T>();
                foreach (var entry in _views)
                {
                    if (entry.HostAddress == (IntPtr)start && entry.ByteLength == byteLength)
                    {
                        region = entry.Region;
                        return true;
                    }
                }
            }
        }

        region = IntPtr.Zero;
        return false;
    }

    /// <summary>Forgets every view.</summary>
    public void Clear() => _views.Clear();
}
