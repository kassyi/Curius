using System.Runtime.InteropServices;

namespace Kassyi.Curius.Core;

// The shadow memory of the race detector (ManagedRaceDetector): for every element of a registered range, the accesses of
// the current epoch that later accesses must be ordered after. An element of a page is one RaceEntry; what does not fit
// into it (several lanes, several warps, atomic operations, an access to part of the element) moves into a RaceExt.

/// <summary>
/// The record of one element of a range, 16 bytes. Its <see cref="Word"/> carries the epoch the record belongs to, a
/// version that a writer advances, and the lock bit of a writer: a reader that finds the word unchanged and unlocked
/// after reading the other fields has read a consistent record.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaceEntry
{
    /// <summary>The mask of the lock bit of <see cref="Word"/>.</summary>
    public const int LockBit = unchecked((int)0x80000000);

    /// <summary>The mask of the epoch in <see cref="Word"/>: the low 24 bits of the epoch, 0 for an empty record.</summary>
    public const int EpochMask = 0x00FFFFFF;

    /// <summary>The value of <see cref="WriteTid"/> and <see cref="ReadTid"/> that stands for nothing.</summary>
    public const ushort None = 0xFFFF;

    /// <summary>
    /// The value of <see cref="ReadTid"/> that stands for reads of two or more warps, whose witnesses are in the extension
    /// that <see cref="ReadClock"/> names; <see cref="WriteTid"/> still holds the last write.
    /// </summary>
    public const ushort ReadMulti = 0xFFFD;

    /// <summary>
    /// The value of <see cref="ReadTid"/> that stands for a record that is kept in the extension that
    /// <see cref="ReadClock"/> names, and nowhere else.
    /// </summary>
    public const ushort Extended = 0xFFFE;

    /// <summary>Bit 31: locked; bits 24-30: version; bits 0-23: epoch.</summary>
    public int Word;

    /// <summary>The thread of the last write, or <see cref="None"/>.</summary>
    public ushort WriteTid;

    /// <summary>The thread of the one read, <see cref="None"/>, <see cref="ReadMulti"/> or <see cref="Extended"/>.</summary>
    public ushort ReadTid;

    /// <summary>The clock of the thread at the last write.</summary>
    public uint WriteClock;

    /// <summary>The clock of the thread at the one read, or the number of the extension.</summary>
    public uint ReadClock;
}
