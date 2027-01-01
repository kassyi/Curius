#nullable enable
namespace Kassyi.Curius.Tests.Shared.Helpers;

/// <summary>
/// The shape that clang needs of generated C++: the next non-empty line after a <c>#pragma unroll</c> starts a loop.
/// </summary>
public static class UnrollPragmaShape
{
    /// <summary>
    /// The first <c>#pragma unroll</c> that no loop keyword follows directly, or <see langword="null"/>.
    /// </summary>
    /// <param name="lines">The lines of one generated or committed text.</param>
    /// <param name="name">What the lines belong to, for the message.</param>
    public static string? FindViolation(IEnumerable<string> lines, string name)
    {
        var lineNumber = 0;
        var pragmaLine = 0;
        ReadOnlySpan<char> pragma = "";
        foreach (var raw in lines)
        {
            lineNumber++;
            var line = raw.AsSpan().Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (pragmaLine != 0 && !IsLoopStart(line))
            {
                return $"{name}({pragmaLine}): '{pragma}' is followed by '{line}' (line {lineNumber}), " +
                       "not a loop keyword";
            }

            pragmaLine = 0;
            if (line.StartsWith("#pragma unroll", StringComparison.Ordinal))
            {
                pragmaLine = lineNumber;
                pragma = line;
            }
        }

        return pragmaLine == 0 ? null : $"{name}({pragmaLine}): '{pragma}' ends the text";
    }

    private static bool IsLoopStart(ReadOnlySpan<char> line) =>
        StartsWithKeyword(line, "for") || StartsWithKeyword(line, "while") || StartsWithKeyword(line, "do");

    private static bool StartsWithKeyword(ReadOnlySpan<char> line, string keyword) =>
        line.StartsWith(keyword, StringComparison.Ordinal) &&
        (line.Length == keyword.Length || !char.IsLetterOrDigit(line[keyword.Length]) && line[keyword.Length] != '_');
}
