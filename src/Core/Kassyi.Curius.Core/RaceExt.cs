using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Core;

/// <summary>
/// What an element remembers when it does not fit into a <see cref="RaceEntry"/>: a body for each range of bytes that
/// was accessed, and the lane sets of its <see cref="RaceSet"/>s.
/// </summary>
internal sealed class RaceExt
{
    private int[] _freeSets = new int[2];
    private int _freeCount;

    // The number of lane sets taken so far
    private int _setCount;

#pragma warning disable SA1401 // Array.Resize takes Bodies by ref; the loop over the bodies reads Count
    /// <summary>The bodies, the first <see cref="Count"/> of them in use.</summary>
    public RaceBody[] Bodies = new RaceBody[2];

    /// <summary>The number of bodies in use.</summary>
    public int Count;
#pragma warning restore SA1401

#pragma warning disable SA1401 // Array.Resize takes the arrays of the lane sets by ref
    /// <summary>The lanes of each lane set as a mask.</summary>
    public uint[] SetMask = new uint[2];

    /// <summary>The clock of each lane of each lane set: set <c>s</c> and lane <c>l</c> at <c>s * 32 + l</c>.</summary>
    public uint[] SetClock = new uint[64];

    /// <summary>The site of each lane of each lane set, indexed like <see cref="SetClock"/>.</summary>
    public int[] SetSite = new int[64];
#pragma warning restore SA1401

    /// <summary>The approximate size in bytes of what the extension holds on to.</summary>
    public int Bytes =>
        (Bodies.Length * Unsafe.SizeOf<RaceBody>()) + (SetMask.Length * 4) + (SetClock.Length * 4) + (SetSite.Length * 4);

    /// <summary>Empties the extension for its next use.</summary>
    public void Reset()
    {
        Count = 0;
        _setCount = 0;
        _freeCount = 0;
    }

    /// <summary>Adds an empty body for the bytes [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>).</summary>
    /// <returns>The index of the body.</returns>
    public int AddBody(int offset, int length)
    {
        if (Count == Bodies.Length)
        {
            Array.Resize(ref Bodies, Bodies.Length * 2);
        }

        Bodies[Count] = new RaceBody { Offset = offset, Length = length };
        return Count++;
    }

    /// <summary>Whether a body overlaps the bytes [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>).</summary>
    public bool HasBodyIn(int offset, int length)
    {
        for (var i = 0; i < Count; i++)
        {
            if (Bodies[i].Overlaps(offset, length))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Makes this extension what <paramref name="source"/> holds of the bytes [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>),
    /// counted from <paramref name="offset"/>: the bodies are cut to those bytes and the lane sets are copied as they are.
    /// </summary>
    public void CopyFrom(RaceExt source, int offset, int length)
    {
        Reset();
        SetMask = (uint[])source.SetMask.Clone();
        SetClock = (uint[])source.SetClock.Clone();
        SetSite = (int[])source.SetSite.Clone();
        _setCount = source._setCount;
        _freeSets = (int[])source._freeSets.Clone();
        _freeCount = source._freeCount;
        for (var i = 0; i < source.Count; i++)
        {
            var body = source.Bodies[i];
            var low = Math.Max(body.Offset, offset);
            var high = Math.Min(body.Offset + body.Length, offset + length);
            if (low >= high)
            {
                continue;
            }

            body.Offset = low - offset;
            body.Length = high - low;
            if (Count == Bodies.Length)
            {
                Array.Resize(ref Bodies, Bodies.Length * 2);
            }

            Bodies[Count++] = body;
        }
    }

    /// <summary>Takes an empty lane set.</summary>
    /// <returns>The index of the set.</returns>
    public int NewSet()
    {
        int set;
        if (_freeCount > 0)
        {
            set = _freeSets[--_freeCount];
        }
        else
        {
            if (_setCount == SetMask.Length)
            {
                Array.Resize(ref SetMask, SetMask.Length * 2);
                Array.Resize(ref SetClock, SetClock.Length * 2);
                Array.Resize(ref SetSite, SetSite.Length * 2);
            }

            set = _setCount++;
        }

        SetMask[set] = 0;
        return set;
    }

    /// <summary>Gives a lane set back.</summary>
    /// <param name="set">The index of the set.</param>
    public void FreeSet(int set)
    {
        if (_freeCount == _freeSets.Length)
        {
            Array.Resize(ref _freeSets, _freeSets.Length * 2);
        }

        _freeSets[_freeCount++] = set;
    }
}
