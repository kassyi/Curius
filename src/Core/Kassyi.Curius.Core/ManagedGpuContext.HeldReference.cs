using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Core;

public static partial class ManagedGpuContext
{
    /// <summary>
    /// Takes the address of a variable for the frame of a state machine, which reads or writes it after a split.
    /// For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the variable.</typeparam>
    /// <param name="variable">An element of an argument of the launch or of the shared memory of the block.</param>
    /// <returns>The address, which stays valid until the grid ends.</returns>
    /// <exception cref="NotSupportedException">
    /// The variable is in memory that the garbage collector may move while the frame holds its address: a static array,
    /// or an array that the kernel or a device function created.
    /// </exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static unsafe ManagedHeldReference<T> __curius_hold_reference<T>(ref readonly T variable)
    {
        // The address is only compared until it is known to be of pinned memory
        var address = (nint)Unsafe.AsPointer(ref Unsafe.AsRef(in variable));
        if (!IsPinnedForLaunch(BlockState, address))
        {
            throw new NotSupportedException(
                "The managed CPU state machine cannot keep a reference to this variable across a barrier, a warp " +
                "operation or a call that may suspend: it is not in an argument of the launch or in shared memory. Copy " +
                "the element into a local first, or use the stack model.");
        }

        return new ManagedHeldReference<T>(address);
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
