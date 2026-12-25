using System.ComponentModel;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// A run of elements of one type that the launcher converts for a group of overlapping arguments
/// (<see cref="HostAliasGroups.GetConversion"/>).
/// </summary>
/// <param name="Group">The group.</param>
/// <param name="Member">The argument whose first element starts the run.</param>
/// <param name="Key">The launcher's number of the element type.</param>
/// <param name="Count">The number of elements.</param>
/// <param name="CopiesIn">Whether the group is copied in (any member is).</param>
/// <param name="CopiesBack">Whether the group is copied back (any member is).</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct HostAliasConversion(
    int Group,
    int Member,
    int Key,
    int Count,
    bool CopiesIn,
    bool CopiesBack);
