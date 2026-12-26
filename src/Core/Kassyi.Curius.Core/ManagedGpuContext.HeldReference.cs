using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Core;

public static partial class ManagedGpuContext
{
    /// <summary>
    /// Keeps a reference to a variable for the frame of a state machine, which reads or writes it after a split.
    /// For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the variable.</typeparam>
    /// <param name="variable">
    /// An element of an argument of the launch, of the shared memory of the block or of one of
    /// <paramref name="owners"/>.
    /// </param>
    /// <param name="owners">The arrays that the variable may lie in when a caller created them.</param>
    /// <returns>The reference, which stays valid until the grid ends.</returns>
    /// <exception cref="NotSupportedException">
    /// The variable is in memory that the garbage collector may move while the frame holds its address, and in none of
    /// <paramref name="owners"/> and no array of <see cref="__curius_created{T}"/>: an array that a device function
    /// created and returned a reference to.
    /// </exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static unsafe ManagedHeldReference<T> __curius_hold_reference<T>(ref readonly T variable,
        params ReadOnlySpan<ManagedReferenceOwner> owners)
    {
        // The address is only compared until it is known to be of pinned memory
        var address = (nint)Unsafe.AsPointer(ref Unsafe.AsRef(in variable));
        if (IsPinnedForLaunch(BlockState, address))
        {
            return new ManagedHeldReference<T>(address);
        }

        foreach (var owner in owners)
        {
            if (owner.TryGetOffset(in variable, out var offset))
            {
                return new ManagedHeldReference<T>(owner.Array, offset);
            }
        }

        // The slot is that of the running block, so the arrays are its own (IsPinnedForLaunch asked for it). The newest
        // first: a loop that creates an array on every turn passes on the last one
        var created = BlockState.CreatedArrays;
        for (var i = created.Count - 1; i >= 0; i--)
        {
            if (created[i].TryGetOffset(in variable, out var offset))
            {
                return new ManagedHeldReference<T>(created[i].Array, offset);
            }
        }

        throw new NotSupportedException(
            "The managed CPU state machine cannot keep a reference to this variable across a barrier, a warp " +
            "operation or a call that may suspend: it is not in an argument of the launch, in shared memory or in an " +
            "array that the kernel created. Copy the element into a local first, or use the stack model.");
    }

    /// <summary>
    /// An array that the variable of <see cref="__curius_hold_reference{T}"/> may lie in. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="array">The array, or <see langword="null"/> for none.</param>
    /// <returns>The array with the size of its data.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ManagedReferenceOwner __curius_owner<T>(T[]? array) =>
        new(array, array is null ? 0 : (nint)array.Length * Unsafe.SizeOf<T>());

    /// <summary>
    /// Remembers an array that the running block creates and passes on in a span or a struct, so that
    /// <see cref="__curius_hold_reference{T}"/> finds it. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="array">The array.</param>
    /// <returns><paramref name="array"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static T[] __curius_created<T>(T[] array)
    {
        // Empties the arrays of the block before this one
        CurrentBlockSlot();
        BlockState.CreatedArrays.Add(__curius_owner(array));
        return array;
    }

    private static bool IsPinnedForLaunch(ManagedBlockState state, nint address)
    {
        foreach (var (start, end) in state.PinnedRanges)
        {
            if (address >= start && address < end)
            {
                return true;
            }
        }

        var slot = CurrentBlockSlot();
        if (state.PerBlockRegions is { } blocks && state.PerBlockRegionCount is { } counts && slot < blocks.Length &&
            blocks[slot] is { } regions)
        {
            for (var i = 0; i < counts[slot]; i++)
            {
                if (regions[i] is { } region && IsInPinnedArray(region.Bytes, address))
                {
                    return true;
                }
            }
        }

        return state.PerBlockDynamic is { } dynamics && slot < dynamics.Length &&
               dynamics[slot] is { } dynamic && IsInPinnedArray(dynamic.Bytes, address);
    }

    // The arrays of the shared memory are allocated on the pinned heap
    private static unsafe bool IsInPinnedArray(byte[] bytes, nint address)
    {
        var start = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(bytes));
        return address >= start && address < start + bytes.Length;
    }

    private static void KeepPinnedRanges(ManagedBlockState state, ReadOnlySpan<ManagedRaceRange> ranges)
    {
        state.PinnedRanges.Clear();
        foreach (var range in ranges)
        {
            state.PinnedRanges.Add((range.Start, range.Start + range.Length));
        }
    }
}
