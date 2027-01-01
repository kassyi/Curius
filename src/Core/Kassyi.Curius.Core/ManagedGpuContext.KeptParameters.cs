using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Core;

public static partial class ManagedGpuContext
{
    /// <summary>
    /// Stores the values of a parameter that a device function changed, when the function stops at a barrier.
    /// </summary>
    /// <typeparam name="T">The type of the values, which contains no reference.</typeparam>
    /// <param name="kept">The bytes that the frame of the function holds, created on first use.</param>
    /// <param name="first">The first value.</param>
    /// <param name="count">The number of values that follow each other from <paramref name="first"/>.</param>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> contains a reference.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __curius_keep<T>(ref byte[]? kept, scoped ref T first, int count)
        where T : allows ref struct
    {
        // The garbage collector does not see a reference in a byte array
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            throw new InvalidOperationException($"The type '{typeof(T)}' contains a reference and cannot be kept.");
        }

        var size = checked(Unsafe.SizeOf<T>() * count);
        kept ??= new byte[size];
        Unsafe.CopyBlockUnaligned(
            ref MemoryMarshal.GetArrayDataReference(kept),
            ref Unsafe.As<T, byte>(ref first),
            (uint)size);
    }

    /// <summary>
    /// Reads back the values that <see cref="__curius_keep{T}"/> stored, when the device function goes on after the
    /// barrier.
    /// </summary>
    /// <typeparam name="T">The type of the values, which contains no reference.</typeparam>
    /// <param name="kept">The bytes that the frame of the function holds.</param>
    /// <param name="first">The first value.</param>
    /// <param name="count">The number of values that follow each other from <paramref name="first"/>.</param>
    /// <exception cref="InvalidOperationException">Nothing of this size was stored.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __curius_restore<T>(byte[]? kept, scoped ref T first, int count)
        where T : allows ref struct
    {
        var size = checked(Unsafe.SizeOf<T>() * count);
        if (kept is null || kept.Length != size || RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            throw new InvalidOperationException($"No value of the type '{typeof(T)}' was kept.");
        }

        Unsafe.CopyBlockUnaligned(
            ref Unsafe.As<T, byte>(ref first),
            ref MemoryMarshal.GetArrayDataReference(kept),
            (uint)size);
    }

    /// <summary>
    /// Records whether a call of a device function is suspended, so that the caller passes the same arguments when it
    /// goes on with the call, and new ones when it calls again.
    /// </summary>
    /// <param name="completed">Whether the call completed.</param>
    /// <param name="suspended">What the frame of the caller holds for the call.</param>
    /// <returns><paramref name="completed"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool __curius_end_call(bool completed, ref bool suspended)
    {
        suspended = !completed;
        return completed;
    }
}
