using Kassyi.Curius.Cpu;

namespace Kassyi.Curius.Tests.Integration;

/// <summary>
/// What the generator writes above a native module (<c>.g.cpp</c>), for the units that these tests write by hand.
/// </summary>
internal static class NativeUnitFixtures
{
    /// <summary>The symbol header on line 1 and the native stacks line on line 2, each with its line break.</summary>
    public static string ModuleHeader(bool runsOnNativeStacks = false) =>
        "// curius-symbols: 0000000000000000\n" + NativeStacksLine.Format(runsOnNativeStacks);

    /// <summary>
    /// <paramref name="content"/> as a <c>.g.cpp</c> unit; a file of another kind is returned as it is.
    /// </summary>
    public static string ForFile(string fileName, string content) =>
        fileName.EndsWith(".g.cpp", StringComparison.Ordinal) ? ModuleHeader() + content : content;
}
