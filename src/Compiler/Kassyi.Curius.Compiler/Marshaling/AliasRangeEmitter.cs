namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Writes the comparison that every launcher family shares (<see cref="AliasGroupEmitter"/> for the kernel launchers,
/// <c>ModuleAliasGroupEmitter</c> for the module launchers): the pins and the range list of the candidate arguments
/// (<see cref="AliasRange"/>) and the call of <c>HostAliasGroups.Find</c>.
/// </summary>
internal static class AliasRangeEmitter
{
    /// <summary>The runtime type that finds and holds the groups.</summary>
    public const string GroupsType = "global::Kassyi.Curius.Runtime.Interop.HostAliasGroups";

    /// <summary>The launcher local that holds the groups, <see langword="null"/> without an overlap.</summary>
    public const string Aliases = CuriusInternalNames.Launcher.Aliases;

    private const string PinsType = "global::Kassyi.Curius.Runtime.Interop.HostAliasPins";
    private const string Held = CuriusInternalNames.Launcher.AliasHeld;
    private const string IntPtrType = HostTypeNames.IntPtr;
    private const string Ranges = CuriusInternalNames.Launcher.AliasRanges;
    private const int RangeFields = 6;

    // fixed (byte* <pin a> = &HostAliasPins.<pin call a>, <pin b> = &HostAliasPins.<pin call b>, ...)
    // { nint* __curius_alias_ranges = stackalloc nint[<6n>];
    //   __curius_alias_ranges[<6k>] = (nint)<pin>; [<6k + 1>] = <byte length>; [<6k + 2>] = sizeof(<T>);
    //   [<6k + 3>] = sizeof(<device T>); [<6k + 4>] = <device alignment>; [<6k + 5>] = <conversion>; ...
    // [WHY] Pinned, every address is read at one time, so two arguments overlap exactly when their ranges do; a group
    // lies in one object, so the offsets stay valid after the arguments are unpinned
    /// <summary>Pins the candidates and fills the range list; returns the <c>fixed</c> statement's scope.</summary>
    public static SourceWriterScope WritePinnedRanges(SourceWriter writer, ImmutableArray<AliasRange> ranges)
    {
        if (ranges.Length == 0)
        {
            return writer.Scope();
        }

        writer.Append("fixed (byte* ");
        for (var k = 0; k < ranges.Length; k++)
        {
            writer.AppendIf(k > 0, ", ");
            writer.Append($"{ranges[k].Pinned} = &{PinsType}.{ranges[k].PinCall}");
        }

        writer.AppendLine(")");
        var scope = writer.Scope();
        writer.AppendLine($"{IntPtrType}* {Ranges} = stackalloc {IntPtrType}[{ranges.Length * RangeFields}];");
        for (var k = 0; k < ranges.Length; k++)
        {
            var at = k * RangeFields;
            writer.AppendLine($"{Ranges}[{at}] = ({IntPtrType}){ranges[k].Pinned};");
            writer.AppendLine($"{Ranges}[{at + 1}] = {ranges[k].ByteLength};");
            writer.AppendLine($"{Ranges}[{at + 2}] = sizeof({ranges[k].ElementType});");
            writer.AppendLine($"{Ranges}[{at + 3}] = sizeof({ranges[k].DeviceElementType});");
            writer.AppendLine($"{Ranges}[{at + 4}] = {ranges[k].Alignment};");
            writer.AppendLine($"{Ranges}[{at + 5}] = {ranges[k].ConversionKey};");
        }

        return scope;
    }

    // __curius_aliases = HostAliasGroups.Find(<ranges>, new byte[] { <traits> }, "<names>"[, <layouts>]);
    /// <summary>Writes the call that finds the groups, inside <see cref="WritePinnedRanges"/>.</summary>
    public static void WriteFind(SourceWriter writer, ImmutableArray<AliasRange> ranges, bool heldArrays = false,
        ImmutableArray<AliasConversion> conversions = default)
    {
        // With held arrays, their entries follow those of the arguments: the traits and the names are completed at run
        // time, as the ranges are (HostAliasHeldArrays.Combine)
        writer.Append($"{Aliases} = {GroupsType}.Find({RangesSpan(ranges, heldArrays)}, ");
        WriteTraitsArgument(writer, ranges, heldArrays);
        writer.Append(", ");
        WriteNamesArgument(writer, ranges, heldArrays);
        WriteLayoutsArgument(writer, conversions);
        writer.AppendLine(");");
    }

    // , static (key, layout) => { switch (key) { case <key>: layout.Of<E, S>(); AliasLayout_<E>(layout, 0, 0); break; ... } }
    // [WHY] The runtime asks for a layout only when arguments of different element types overlap; the delegate is cached,
    // so a launch without an overlap allocates nothing for it
    /// <summary>Writes the layouts of the converted element types as the last argument, or nothing without any.</summary>
    public static void WriteLayoutsArgument(SourceWriter writer, ImmutableArray<AliasConversion> conversions)
    {
        if (conversions.IsDefaultOrEmpty)
        {
            return;
        }

        writer.AppendLine(", static (key, layout) =>");
        using (writer.Scope())
        {
            writer.AppendLine("switch (key)");
            using (writer.Scope())
            {
                foreach (var conversion in conversions)
                {
                    writer.AppendLine($"case {conversion.Key}:");
                    writer.AppendLine($"layout.Of<{conversion.HostType}, {conversion.ShadowType}>();");
                    writer.AppendLine($"{conversion.LayoutMethod}(layout, 0, 0);");
                    writer.AppendLine("break;");
                }
            }
        }
    }

    /// <summary>Writes the traits array argument (including held arrays when present).</summary>
    public static void WriteTraitsArgument(SourceWriter writer, ImmutableArray<AliasRange> ranges,
        bool heldArrays = false)
    {
        writer.AppendIf(heldArrays, $"{Held}.Combine(");
        writer.Append("new byte[] ");
        using (writer.Braces())
        {
            for (var k = 0; k < ranges.Length; k++)
            {
                writer.AppendIf(k > 0, ", ");
                writer.Append($"{(int)ranges[k].Traits}");
            }
        }

        writer.AppendIf(heldArrays, ")");
    }

    /// <summary>Writes the comma-separated names argument (including held arrays when present).</summary>
    public static void WriteNamesArgument(SourceWriter writer, ImmutableArray<AliasRange> ranges,
        bool heldArrays = false)
    {
        writer.AppendIf(heldArrays, $"{Held}.Combine(");
        writer.Append("\"");
        for (var k = 0; k < ranges.Length; k++)
        {
            writer.AppendIf(k > 0, ",");
            writer.Append(ranges[k].Name);
        }

        writer.Append("\"");
        writer.AppendIf(heldArrays, ")");
    }

    /// <summary>The range list as the span that the <c>HostAliasGroups</c> methods take.</summary>
    public static string RangesSpan(ImmutableArray<AliasRange> ranges) =>
        ranges.Length == 0
            ? $"global::System.ReadOnlySpan<{IntPtrType}>.Empty"
            : $"new global::System.ReadOnlySpan<{IntPtrType}>({Ranges}, {ranges.Length * RangeFields})";

    /// <summary>
    /// The range list, followed by the entries of the held arrays when the launch compares them
    /// (<see cref="LaunchAliasPlan.HasHeldArrays"/>).
    /// </summary>
    public static string RangesSpan(ImmutableArray<AliasRange> ranges, bool heldArrays) =>
        heldArrays ? $"{Held}.Combine({RangesSpan(ranges)})" : RangesSpan(ranges);
}
