namespace Kassyi.Curius.Core;

/// <summary>
/// A part that moved: the bytes [<paramref name="OldStart"/>, <paramref name="OldEnd"/>) were copied to
/// <paramref name="NewStart"/>. <see cref="None"/> is no move.
/// </summary>
internal readonly record struct RaceMove(nint OldStart, nint OldEnd, nint NewStart)
{
    /// <summary>No part moved.</summary>
    public static RaceMove None => default;

    /// <summary>Whether the byte at <paramref name="address"/> is in the part that moved.</summary>
    public bool Contains(nint address) => address >= OldStart && address < OldEnd;

    /// <summary>The address that the byte at <paramref name="address"/> has after the move.</summary>
    public nint Map(nint address) => Contains(address) ? address - OldStart + NewStart : address;
}
