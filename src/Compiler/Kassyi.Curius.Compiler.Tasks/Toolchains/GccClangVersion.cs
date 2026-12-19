namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>
/// Reads the first line of <c>g++ --version</c> or <c>clang++ --version</c> to decide which options are accepted.
/// </summary>
internal static class GccClangVersion
{
    private const int FirstGccWithNoFiniteLoops = 10;
    private const int FirstClangWithNoFiniteLoops = 12;

    /// <summary>
    /// Whether the version line is that of Clang (<c>Ubuntu clang version 18.1.3 (1ubuntu1)</c>) and not of GCC.
    /// </summary>
    public static bool IsClang(string versionLine) =>
        versionLine.IndexOf("clang", StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>
    /// Whether the compiler accepts <c>-fno-finite-loops</c>: GCC from 10 and Clang from 12. A line without a readable
    /// version (<c>unknown</c>, an empty line) is accepted, because both releases are old and such a compiler is most
    /// likely newer.
    /// </summary>
    public static bool AcceptsNoFiniteLoops(string versionLine)
    {
        var isClang = IsClang(versionLine);
        var major = isClang ? ReadClangMajor(versionLine) : ReadGccMajor(versionLine);
        return major < 0 || major >= (isClang ? FirstClangWithNoFiniteLoops : FirstGccWithNoFiniteLoops);
    }

    // "Ubuntu clang version 18.1.3 (1ubuntu1)": the number after "version "
    private static int ReadClangMajor(string versionLine)
    {
        var line = versionLine.AsSpan();
        var marker = line.IndexOf("version ".AsSpan(), StringComparison.OrdinalIgnoreCase);
        return marker < 0 ? -1 : ReadNumber(line.Slice(marker + "version ".Length));
    }

    // "g++ (Ubuntu 13.3.0-6ubuntu2~24.04) 13.3.0": the number after the parenthesis that closes the first one. The
    // package part can hold parentheses of its own ("g++ (Vendor (build 7) 9) 11.2.0")
    private static int ReadGccMajor(string versionLine)
    {
        var line = versionLine.AsSpan();
        var open = line.IndexOf('(');
        if (open < 0)
        {
            return -1;
        }

        var depth = 0;
        for (var i = open; i < line.Length; i++)
        {
            if (line[i] == '(')
            {
                depth++;
            }
            else if (line[i] == ')' && --depth == 0)
            {
                return ReadNumber(line.Slice(i + 1));
            }
        }

        return -1;
    }

    // The digits at the start of the text after its leading spaces, or -1 when it does not start with a digit
    private static int ReadNumber(ReadOnlySpan<char> text)
    {
        var start = 0;
        while (start < text.Length && text[start] == ' ')
        {
            start++;
        }

        var value = 0;
        var end = start;
        while (end < text.Length && text[end] is >= '0' and <= '9')
        {
            // Nine digits stay below int.MaxValue; a longer number is no version
            if (end - start >= 9)
            {
                return -1;
            }

            value = value * 10 + (text[end] - '0');
            end++;
        }

        return end == start ? -1 : value;
    }
}
