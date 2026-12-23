using System.Globalization;

namespace Kassyi.Curius.Compiler.Generators;

/// <summary>
/// Reads <c>provisional.yml</c>: a YAML list with one mapping per form that is stopped until its issue is done (the keys
/// are described at the top of the file). A missing, unknown or repeated key is an error with its line, and so is an
/// entry out of the order of the issue numbers.
/// </summary>
public static class ProvisionalDiagnosticReader
{
    /// <summary>The prefix of a provisional diagnostic ID; the number of its issue follows in four digits.</summary>
    public const string IdPrefix = "CTMP";

    private const string IssueUrl = "https://github.com/kassyi/Curius/issues/";
    private const int MaxIssue = 9999;

    private static readonly string[] s_keys = ["name", "issue", "form", "reason", "closesWhen", "added"];

    /// <summary>Reads the definitions of <paramref name="path"/>, in file order; none for a file without entries.</summary>
    /// <exception cref="GeneratorInputException">The file is missing or is not a list of complete entries.</exception>
    public static List<DiagnosticDefinition> Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new GeneratorInputException(path, 0, "The provisional diagnostics file does not exist.");
        }

        YamlNode root;
        try
        {
            root = YamlSubsetParser.Parse(File.ReadAllText(path, Encoding.UTF8));
        }
        catch (NativeApiReadException ex)
        {
            throw new GeneratorInputException(path, ex.ToError().Line, ex.Message);
        }

        // Comments alone: no form is stopped
        if (root is YamlScalar { IsNull: true })
        {
            return [];
        }

        if (root is not YamlSequence list)
        {
            throw new GeneratorInputException(
                path, root.Line, "The file must hold a YAML list of provisional diagnostics.");
        }

        var definitions = new List<DiagnosticDefinition>(list.Items.Count);
        var previousIssue = 0;
        foreach (var item in list.Items)
        {
            if (item is not YamlMapping entry)
            {
                throw new GeneratorInputException(path, item.Line, "Each provisional diagnostic must be a mapping.");
            }

            definitions.Add(ReadEntry(path, entry, ref previousIssue));
        }

        return definitions;
    }

    private static DiagnosticDefinition ReadEntry(string path, YamlMapping entry, ref int previousIssue)
    {
        foreach (var (key, node) in entry.Entries)
        {
            if (Array.IndexOf(s_keys, key) < 0)
            {
                throw new GeneratorInputException(path, node.Line, $"Unknown key '{key}'.");
            }
        }

        var name = Text(path, entry, "name").Value;
        var issue = ReadIssue(path, entry);
        if (issue <= previousIssue)
        {
            throw new GeneratorInputException(
                path,
                entry.Line,
                $"Issue {issue} follows issue {previousIssue}. Keep one entry per issue, in ascending order.");
        }

        previousIssue = issue;
        var form = Text(path, entry, "form").Value;
        var reason = Text(path, entry, "reason").Value;
        var closesWhen = Text(path, entry, "closesWhen").Value;
        var added = Text(path, entry, "added");
        if (!DateOnly.TryParseExact(added.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw new GeneratorInputException(
                path, added.Line, $"The value of 'added' must be a date as yyyy-MM-dd, not '{added.Value}'.");
        }

        var url = $"{IssueUrl}{issue}";
        return new DiagnosticDefinition
        {
            Name = name,
            Id = $"{IdPrefix}{issue:D4}",
            Title = $"Not supported yet: {form}",
            MessageFormat = $"'{form}' is stopped for now, because {reason}. " +
                            $"This diagnostic is removed when {closesWhen} ({url}, added {added.Value}).",
            Category = "CuriusTranspiler",
            DefaultSeverity = "Error",
            IsEnabledByDefault = true,
            HelpLinkUri = url,
            // A suppressed error would let the wrong result through
            IsNotConfigurable = true,
        };
    }

    private static int ReadIssue(string path, YamlMapping entry)
    {
        var scalar = Text(path, entry, "issue");
        return int.TryParse(scalar.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var issue) &&
               issue is >= 1 and <= MaxIssue
            ? issue
            : throw new GeneratorInputException(
                path, scalar.Line, $"The value of 'issue' must be a number from 1 to {MaxIssue}, not '{scalar.Value}'.");
    }

    private static YamlScalar Text(string path, YamlMapping entry, string key)
    {
        if (!entry.TryGetValue(key, out var node))
        {
            throw new GeneratorInputException(path, entry.Line, $"The key '{key}' is missing.");
        }

        return node is YamlScalar { IsNull: false } scalar && !string.IsNullOrWhiteSpace(scalar.Value)
            ? scalar
            : throw new GeneratorInputException(
                path, node.Line, $"The value of '{key}' must be a text that is not empty.");
    }
}
