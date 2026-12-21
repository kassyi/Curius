namespace Kassyi.Curius.Cpu;

/// <summary>
/// The line that a native CPU module (<c>.g.cpp</c>) carries on line 2, below the <c>// curius-symbols:</c> header:
/// <c>// curius:native-stacks true</c> when the module runs its GPU threads on native stacks, <c>false</c> when it does
/// not.
/// </summary>
/// <remarks>
/// The generator decides per module and writes the line into every translation unit (<c>AotModuleWriter</c>); the
/// build task reads it to add <c>-fstack-clash-protection</c> to the compile and <c>-Wl,-z,nodelete</c> to the link of
/// the module (<c>NativeUnitFile</c>). Both compile this file, so the format has one definition. It is line 2 and a
/// line of its own so that the source hash (which starts after line 1) and the comparison of two modules see it.
/// </remarks>
internal static class NativeStacksLine
{
    /// <summary>The start of the line; <c>true</c> or <c>false</c> follows after a space.</summary>
    public const string Marker = "// curius:native-stacks";

    /// <summary>The line for a module, with its line break.</summary>
    public static string Format(bool runsOnNativeStacks) =>
        Marker + (runsOnNativeStacks ? " true" : " false") + "\n";

    /// <summary>
    /// Reads <paramref name="line"/> (without its line break; a trailing carriage return is ignored). Anything but the
    /// two exact forms is not a mark.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<char> line, out bool runsOnNativeStacks)
    {
        runsOnNativeStacks = false;
        if (!line.IsEmpty && line[line.Length - 1] == '\r')
        {
            line = line.Slice(0, line.Length - 1);
        }

        if (!line.StartsWith(Marker.AsSpan(), StringComparison.Ordinal))
        {
            return false;
        }

        var value = line.Slice(Marker.Length);
        if (value.Equals(" true".AsSpan(), StringComparison.Ordinal))
        {
            runsOnNativeStacks = true;
            return true;
        }

        return value.Equals(" false".AsSpan(), StringComparison.Ordinal);
    }
}
