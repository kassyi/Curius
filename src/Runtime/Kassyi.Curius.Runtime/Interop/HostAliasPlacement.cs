namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// Places a group of overlapping arguments whose elements the launcher converts in different ways (an element and a
/// field of it, two views that start at different fields) in one device region: every byte and every array or view field
/// that two of them share on the host gets one device address.
/// </summary>
/// <remarks>
/// Each member has one unknown, the device address of its first element. A field that two members share fixes the distance
/// between theirs, so the members are placed one after another from the longest converted one, and every pair is then
/// checked: what is one variable on the host is one on the device, and what is not is not. A group for which no such
/// placement exists throws <see cref="NotSupportedException"/>.
/// </remarks>
internal static class HostAliasPlacement
{
    private const int F = HostAliasGroups.RangeFields;

    private enum SegmentKind
    {
        Padding,
        Bytes,
        Reference,

        // A reference that the device does not have
        HostOnly,
    }

    // A run of bytes of a member, by its offsets from the start of the member
    private readonly record struct Segment(SegmentKind Kind, nint Host, nint Device, nint Size, Type? Reference);

    /// <summary>
    /// Places the members of group <paramref name="group"/> and gives their offsets on the device. Its extent on the host,
    /// its <see cref="HostAliasGroup.Leader"/> and <paramref name="offsets"/> are set before.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="ranges">
    /// The range list of
    /// <see cref="HostAliasGroups.Find(ReadOnlySpan{nint}, ReadOnlySpan{byte}, string, HostAliasLayoutSource)"/>.
    /// </param>
    /// <param name="groupOf">The group of each argument.</param>
    /// <param name="g">The number of the group.</param>
    /// <param name="layouts">The layouts of the converted element types.</param>
    /// <param name="offsets">The host offset of each argument in its group.</param>
    /// <param name="deviceOffsets">The device offset of each argument in its group, set for the members.</param>
    /// <exception cref="NotSupportedException">No device region holds the members together.</exception>
    public static void Place(ref HostAliasGroup group, ReadOnlySpan<nint> ranges, int[] groupOf, int g,
        HostAliasLayoutSource layouts, nint[] offsets, nint[] deviceOffsets)
    {
        var members = GetMembers(group.Names, ranges, groupOf, g, layouts, offsets);
        var anchor = GetAnchor(members);
        PlaceMembers(members, anchor, group.Names);
        Check(members, group.Names);

        nint start = 0;
        nint end = 0;
        foreach (var member in members)
        {
            start = nint.Min(start, member.Device);
            end = nint.Max(end, member.Device + member.DeviceLength);
        }

        for (var i = 0; i < members.Length; i++)
        {
            members[i].Device -= start;
            deviceOffsets[members[i].Index] = members[i].Device;
            group.HoldsReferences |= members[i].Layout?.HoldsReferences == true;
        }

        group.DeviceLength = end - start;
        group.ConversionKey = members[anchor].Key;
        group.Members = members;
        group.Conversions = GetConversions(members);
    }

    /// <summary>
    /// Whether an array of the elements of <paramref name="layout"/> that starts <paramref name="pad"/> bytes before the
    /// group has the fields of every member at the same places, so that the members can view it.
    /// </summary>
    public static bool CanView(HostAliasPlacedMember[] members, HostAliasLayout layout, nint pad, nint length)
    {
        var storage = new HostAliasPlacedMember { Layout = layout, Host = -pad, HostLength = length };
        foreach (var member in members)
        {
            if (Relate(storage, member, out _) != null)
            {
                return false;
            }
        }

        return true;
    }

    private static HostAliasPlacedMember[] GetMembers(string names, ReadOnlySpan<nint> ranges, int[] groupOf, int g,
        HostAliasLayoutSource layouts, nint[] offsets)
    {
        var known = new Dictionary<int, HostAliasLayout>();
        var members = new List<HostAliasPlacedMember>();
        for (var i = 0; i < groupOf.Length; i++)
        {
            if (groupOf[i] != g)
            {
                continue;
            }

            var key = (int)ranges[(i * F) + 5];
            var length = ranges[(i * F) + 1];
            HostAliasLayout? layout = null;
            if (key != 0 && !known.TryGetValue(key, out layout))
            {
                layout = new HostAliasLayout();
                layouts(key, layout);
                known.Add(key, layout);
            }

            if (layout is { HostSize: 0 })
            {
                throw HostAliasGrouping.HeldWithoutConversion(names);
            }

            members.Add(new HostAliasPlacedMember
            {
                Index = i,
                Key = key,
                Layout = layout,
                Host = offsets[i],
                HostLength = length,
                DeviceLength = layout is null ? length : length / layout.HostSize * layout.DeviceSize
            });
        }

        return members.ToArray();
    }

    // The longest converted member
    private static int GetAnchor(HostAliasPlacedMember[] members)
    {
        var anchor = -1;
        for (var i = 0; i < members.Length; i++)
        {
            if (members[i].Layout is not null &&
                (anchor < 0 || members[i].HostLength > members[anchor].HostLength))
            {
                anchor = i;
            }
        }

        return anchor;
    }

    // The device address of each member relative to the anchor's, through the members that it overlaps
    private static void PlaceMembers(HostAliasPlacedMember[] members, int anchor, string names)
    {
        var placed = new bool[members.Length];
        placed[anchor] = true;
        var reached = new Queue<int>();
        reached.Enqueue(anchor);
        while (reached.TryDequeue(out var i))
        {
            for (var j = 0; j < members.Length; j++)
            {
                if (!placed[j] && Overlaps(members[i], members[j]))
                {
                    if (Relate(members[i], members[j], out var distance) is { } reason)
                    {
                        throw NotPlaced(names, reason);
                    }

                    members[j].Device = members[i].Device + distance;
                    placed[j] = true;
                    reached.Enqueue(j);
                }
            }
        }
    }

    private static void Check(HostAliasPlacedMember[] members, string names)
    {
        for (var i = 0; i < members.Length; i++)
        {
            for (var j = i + 1; j < members.Length; j++)
            {
                if (Overlaps(members[i], members[j]))
                {
                    if (Relate(members[i], members[j], out var distance) is { } reason)
                    {
                        throw NotPlaced(names, reason);
                    }

                    if (distance != members[j].Device - members[i].Device)
                    {
                        throw NotPlaced(names, Spacing);
                    }
                }

                if (!IsApartOnDevice(members[i], members[j]))
                {
                    throw NotPlaced(names, Spacing);
                }
            }
        }
    }

    private static bool Overlaps(in HostAliasPlacedMember a, in HostAliasPlacedMember b) =>
        a.Host < b.Host + b.HostLength && b.Host < a.Host + a.HostLength;

    // The distance on the device from the start of a to the start of b that gives what they share on the host one
    // address, or the reason why there is none
    // [WHY] The fields of both repeat after the least common multiple of their element sizes, so two such periods show
    // every pair of fields that meets, and the distance between the periods as well, however long the members are
    private static string? Relate(in HostAliasPlacedMember a, in HostAliasPlacedMember b, out nint distance)
    {
        distance = 0;
        var found = false;
        var at = nint.Max(a.Host, b.Host);
        var end = nint.Min(a.Host + a.HostLength, b.Host + b.HostLength);
        end = nint.Min(end, at + (2 * LeastCommonMultiple(a.Layout?.HostSize ?? 1, b.Layout?.HostSize ?? 1)));
        while (at < end)
        {
            var x = HostSegment(a, at - a.Host);
            var y = HostSegment(b, at - b.Host);
            if (GetConflict(a, x, b, y) is { } reason)
            {
                return reason;
            }

            if (x.Kind == y.Kind && x.Kind is (SegmentKind.Bytes or SegmentKind.Reference))
            {
                var between = x.Device + (at - a.Host - x.Host) - (y.Device + (at - b.Host - y.Host));
                if (found && between != distance)
                {
                    return Spacing;
                }

                distance = between;
                found = true;
            }

            at = nint.Min(a.Host + x.Host + x.Size, b.Host + y.Host + y.Size);
        }

        return found ? null : PaddingOnly;
    }

    // Why the runs x of a and y of b, which meet on the host, cannot be one variable on the device
    private static string? GetConflict(in HostAliasPlacedMember a, in Segment x, in HostAliasPlacedMember b,
        in Segment y)
    {
        if (x.Kind == SegmentKind.Padding || y.Kind == SegmentKind.Padding)
        {
            // Bytes that the device reads as they are may cover the padding of an element: they are copied by
            // themselves. A field in the padding of another converted element would be lost when that one is converted
            return x.Kind == y.Kind || a.Layout is null || b.Layout is null ? null : DifferentFields;
        }

        if (x.Kind == SegmentKind.Bytes && y.Kind == SegmentKind.Bytes)
        {
            return null;
        }

        if (x.Kind == SegmentKind.Bytes || y.Kind == SegmentKind.Bytes)
        {
            return ReferenceBytes;
        }

        return x.Kind == y.Kind && x.Reference == y.Reference && a.Host + x.Host == b.Host + y.Host
            ? null
            : DifferentFields;
    }

    // Whether the members hold one variable at every device address that both have a field at
    private static bool IsApartOnDevice(in HostAliasPlacedMember a, in HostAliasPlacedMember b)
    {
        var at = nint.Max(a.Device, b.Device);
        var end = nint.Min(a.Device + a.DeviceLength, b.Device + b.DeviceLength);
        // As in Relate, when both advance by the same host bytes in one period; otherwise they drift apart
        var (hostA, deviceA) = (a.Layout?.HostSize ?? 1, a.Layout?.DeviceSize ?? 1);
        var (hostB, deviceB) = (b.Layout?.HostSize ?? 1, b.Layout?.DeviceSize ?? 1);
        var period = LeastCommonMultiple(deviceA, deviceB);
        if (period / deviceA * hostA == period / deviceB * hostB)
        {
            end = nint.Min(end, at + (2 * period));
        }

        while (at < end)
        {
            var x = DeviceSegment(a, at - a.Device);
            var y = DeviceSegment(b, at - b.Device);
            if (x.Kind != y.Kind)
            {
                // A field in the padding of a converted element is lost when that element is converted; bytes are
                // copied after it
                var isBytesOverPadding = (a.Layout is null && y.Kind == SegmentKind.Padding) ||
                    (b.Layout is null && x.Kind == SegmentKind.Padding);
                if (!isBytesOverPadding)
                {
                    return false;
                }
            }
            else if (x.Kind != SegmentKind.Padding)
            {
                var atHost = a.Host + x.Host + (at - a.Device - x.Device);
                var isShared = atHost == b.Host + y.Host + (at - b.Device - y.Device) &&
                    (x.Kind == SegmentKind.Bytes || a.Device + x.Device == b.Device + y.Device);
                if (!isShared)
                {
                    return false;
                }
            }

            at = nint.Min(a.Device + x.Device + x.Size, b.Device + y.Device + y.Size);
        }

        return true;
    }

    // The run at byte <at> of the member on the host; Size is the size there
    private static Segment HostSegment(in HostAliasPlacedMember member, nint at)
    {
        if (member.Layout is not { } layout)
        {
            return new Segment(SegmentKind.Bytes, 0, 0, member.HostLength, null);
        }

        var element = at / layout.HostSize;
        var start = element * layout.HostSize;
        var fields = layout.ByHost;
        var next = Count(fields, at - start, static field => field.Host);
        if (next > 0 && fields[next - 1] is var found && at - start < found.Host + found.HostSize)
        {
            return new Segment(GetKind(found), start + found.Host, (element * layout.DeviceSize) + found.Device,
                found.HostSize, found.Reference);
        }

        var end = next < fields.Length ? fields[next].Host : layout.HostSize;
        return new Segment(SegmentKind.Padding, at, 0, start + end - at, null);
    }

    // The run at byte <at> of the member on the device; Size is the size there
    private static Segment DeviceSegment(in HostAliasPlacedMember member, nint at)
    {
        if (member.Layout is not { } layout)
        {
            return new Segment(SegmentKind.Bytes, 0, 0, member.DeviceLength, null);
        }

        var element = at / layout.DeviceSize;
        var start = element * layout.DeviceSize;
        var fields = layout.ByDevice;
        var next = Count(fields, at - start, static field => field.Device);
        if (next > 0 && fields[next - 1] is var found && at - start < found.Device + found.DeviceSize)
        {
            return new Segment(GetKind(found), (element * layout.HostSize) + found.Host, start + found.Device,
                found.DeviceSize, found.Reference);
        }

        var end = next < fields.Length ? fields[next].Device : layout.DeviceSize;
        return new Segment(SegmentKind.Padding, 0, at, start + end - at, null);
    }

    private static SegmentKind GetKind(in HostAliasLayout.Field field) =>
        field.Reference is null ? SegmentKind.Bytes
        : field.Device < 0 ? SegmentKind.HostOnly
        : SegmentKind.Reference;

    // The number of fields that start at or before <at>
    private static int Count(ReadOnlySpan<HostAliasLayout.Field> fields, nint at,
        Func<HostAliasLayout.Field, nint> start)
    {
        var low = 0;
        var high = fields.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (start(fields[middle]) <= at)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    // The converted members that no longer converted member covers: converting these converts every element
    private static int[] GetConversions(HostAliasPlacedMember[] members)
    {
        var order = new List<int>();
        for (var i = 0; i < members.Length; i++)
        {
            if (members[i].Layout is not null)
            {
                order.Add(i);
            }
        }

        order.Sort((i, j) => members[i].HostLength != members[j].HostLength
            ? members[j].HostLength.CompareTo(members[i].HostLength)
            : i.CompareTo(j));
        var kept = new List<int>();
        foreach (var i in order)
        {
            var covered = false;
            foreach (var j in kept)
            {
                covered |= members[j].Host <= members[i].Host &&
                    members[i].Host + members[i].HostLength <= members[j].Host + members[j].HostLength;
            }

            if (!covered)
            {
                kept.Add(i);
            }
        }

        return kept.ToArray();
    }

    private static nint LeastCommonMultiple(nint a, nint b)
    {
        var (x, y) = (a, b);
        while (y != 0)
        {
            (x, y) = (y, x % y);
        }

        return checked(a / x * b);
    }

    private const string ReferenceBytes =
        "one of them reads or writes the bytes of an array or view field, which is a reference on the host and has " +
        "another form on the device";

    private const string DifferentFields =
        "a field of one lies on fields of another type, or on no field, in the other, which the device layouts place " +
        "apart";

    private const string Spacing =
        "the host and device layouts of their elements differ, so what is one variable on the host has no one address " +
        "in the device layouts of both";

    private const string PaddingOnly = "they share no field, only the padding between the fields";

    private static NotSupportedException NotPlaced(string names, string reason) =>
        new($"The arguments '{names}' overlap one memory, but no device region holds both: {reason}. Pass views that " +
            "share whole fields of the same types, or copy one of the arguments. " + HostAliasGrouping.ReadOnlyHint);
}

/// <summary>One argument in a group that <see cref="HostAliasPlacement"/> placed.</summary>
internal struct HostAliasPlacedMember
{
    // The number of the argument in the launch
    public int Index;
    public int Key;

    // Null for bytes that the device reads as they are
    public HostAliasLayout? Layout;

    // The start in the group and the length, on the host and on the device
    public nint Host;
    public nint HostLength;
    public nint Device;
    public nint DeviceLength;
}
