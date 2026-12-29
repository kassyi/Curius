using System.Text;

namespace Kassyi.Curius.Compiler.Tasks;

public static class NvccOutputParser
{
    private static bool HasSpill(string line)
    {
        const string Target = "bytes spill";
        var index = 0;
        while (index < line.Length)
        {
            var found = line.IndexOf(Target, index, StringComparison.OrdinalIgnoreCase);
            if (found <= 0)
            {
                return false;
            }

            var i = found - 1;
            while (i >= 0 && char.IsWhiteSpace(line[i]))
            {
                i--;
            }

            var endOfDigits = i;
            while (i >= 0 && char.IsDigit(line[i]))
            {
                i--;
            }

            var startOfDigits = i + 1;
            if (startOfDigits <= endOfDigits && line[startOfDigits] != '0')
            {
                return true;
            }

            index = found + Target.Length;
        }

        return false;
    }

    public static bool HasRegisterSpill(
        string output,
        string error,
        out string errorMessage,
        ISet<string>? suppressedFunctions = null)
    {
        var spillLines = new List<string>();
        CollectSpills(error, suppressedFunctions, spillLines);
        CollectSpills(output, suppressedFunctions, spillLines);

        if (spillLines.Count == 0)
        {
            errorMessage = "";
            return false;
        }

        var sb = new StringBuilder();
        sb.AppendLine("Register spill detected during PTX compilation.");
        sb.AppendLine("Details:");
        var distinctSpills = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spill in spillLines)
        {
            if (distinctSpills.Add(spill))
            {
                sb.AppendLine($"  - {spill}");
            }
        }

        sb.Append(
            "Please reduce register pressure (e.g. by avoiding excessive inlining or large stack allocations in " +
            "GPU kernels).");

        errorMessage = sb.ToString();
        return true;
    }

    private static void CollectSpills(string text, ISet<string>? suppressedFunctions, List<string> spillLines)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var functionContext = "";
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.IndexOf("Function properties for", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                functionContext = line.AsSpan().Trim().ToString();
            }

            var isWarningSpill = line.IndexOf("ptxas warning", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                 line.IndexOf("spill", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isWarningSpill && !HasSpill(line))
            {
                continue;
            }

            var trimmed = line.AsSpan().Trim().ToString();
            if (SpillSuppression.IsSuppressed(trimmed, suppressedFunctions) ||
                (!isWarningSpill && SpillSuppression.IsSuppressed(functionContext, suppressedFunctions)))
            {
                continue;
            }

            if (isWarningSpill)
            {
                spillLines.Add(trimmed);
            }
            else if (!string.IsNullOrEmpty(functionContext))
            {
                spillLines.Add($"{functionContext} -> {trimmed}");
            }
            else
            {
                spillLines.Add(trimmed);
            }
        }
    }

    /// <summary>
    /// Finds the ptxas error of an entry function whose static shared memory is above the 48 KB of a block
    /// (<c>Entry function '_Z3foo' uses too much shared data (0x10004 bytes, 0xc000 max)</c>).
    /// </summary>
    /// <param name="text">The output of nvcc.</param>
    /// <param name="entryFunction">The entry function as ptxas names it.</param>
    /// <param name="usedBytes">The bytes the function uses.</param>
    /// <param name="maxBytes">The bytes a block can have.</param>
    public static bool TryFindSharedMemoryOverflow(string text, out string entryFunction, out long usedBytes,
        out long maxBytes)
    {
        entryFunction = "";
        usedBytes = 0;
        maxBytes = 0;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        const string Marker = "uses too much shared data (0x";
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var marker = line.IndexOf(Marker, StringComparison.Ordinal);
            if (marker < 0)
            {
                continue;
            }

            var numbers = line.AsSpan(marker + Marker.Length);
            var usedEnd = numbers.IndexOf(" bytes, 0x".AsSpan(), StringComparison.Ordinal);
            var maxEnd = numbers.IndexOf(" max)".AsSpan(), StringComparison.Ordinal);
            if (usedEnd < 0 || maxEnd < usedEnd + " bytes, 0x".Length ||
                !TryParseHex(numbers.Slice(0, usedEnd), out usedBytes) ||
                !TryParseHex(
                    numbers.Slice(usedEnd + " bytes, 0x".Length, maxEnd - usedEnd - " bytes, 0x".Length),
                    out maxBytes))
            {
                continue;
            }

            const char Quote = '\'';
            var nameStart = line.IndexOf(Quote, 0, marker);
            var nameEnd = nameStart < 0 ? -1 : line.IndexOf(Quote, nameStart + 1, marker - nameStart - 1);
            entryFunction = nameStart >= 0 && nameEnd > nameStart
                ? line.AsSpan(nameStart + 1, nameEnd - nameStart - 1).ToString()
                : "";
            return true;
        }

        return false;
    }

    // long.TryParse with AllowHexSpecifier, which takes no span on netstandard2.0: 16 digits fill the 64 bits, and a
    // number with more significant digits is rejected
    private static bool TryParseHex(ReadOnlySpan<char> digits, out long value)
    {
        value = 0;
        if (digits.IsEmpty)
        {
            return false;
        }

        var bits = 0UL;
        foreach (var c in digits)
        {
            var digit = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => c - 'a' + 10,
                >= 'A' and <= 'F' => c - 'A' + 10,
                _ => -1,
            };
            if (digit < 0 || bits >> 60 != 0)
            {
                return false;
            }

            bits = (bits << 4) | (uint)digit;
        }

        value = unchecked((long)bits);
        return true;
    }

    public static IReadOnlyList<NativeCompilerWarning> ExtractWarnings(
        string output,
        string error,
        ISet<string>? suppressedFunctions = null)
    {
        var warnings = new List<NativeCompilerWarning>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ExtractWarningsFromStream(output, suppressedFunctions, warnings, seen);
        ExtractWarningsFromStream(error, suppressedFunctions, warnings, seen);
        return warnings;
    }

    private static void ExtractWarningsFromStream(
        string text,
        ISet<string>? suppressedFunctions,
        List<NativeCompilerWarning> warnings,
        HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        using var reader = new StringReader(text);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) != null)
        {
            var line = rawLine.AsSpan().Trim().ToString();
            if (line.Length == 0)
            {
                continue;
            }

            // Register spill lines are handled by HasRegisterSpill (CURI5001).
            if (HasSpill(line) ||
                (line.IndexOf("ptxas warning", StringComparison.OrdinalIgnoreCase) >= 0 &&
                 line.IndexOf("spill", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                continue;
            }

            // Stack size indeterminate warnings on functions with CURI5001 suppression (intentional recursion tests).
            if (line.IndexOf("ptxas warning", StringComparison.OrdinalIgnoreCase) >= 0 &&
                line.IndexOf("Stack size for entry function", StringComparison.OrdinalIgnoreCase) >= 0 &&
                SpillSuppression.IsSuppressed(line, suppressedFunctions))
            {
                continue;
            }

            if (NvccWarningLineParser.TryParseWarningLine(line, out var warning) && seen.Add(line))
            {
                warnings.Add(warning);
            }
        }
    }


    public static void LogCompilerWarnings(
        TaskLoggingHelper log,
        string defaultFile,
        string output,
        string error,
        ISet<string>? suppressedFunctions = null)
    {
        var warnings = ExtractWarnings(output, error, suppressedFunctions);
        if (warnings.Count == 0)
        {
            return;
        }

        foreach (var warning in warnings)
        {
            log.LogWarning(
                subcategory: null,
                warningCode: warning.Code,
                helpKeyword: null,
                file: !string.IsNullOrEmpty(warning.File) ? warning.File : defaultFile,
                lineNumber: warning.Line,
                columnNumber: warning.Column,
                endLineNumber: 0,
                endColumnNumber: 0,
                message: warning.Message);
        }

        RenamedIdentifierLogger.LogRenamedIdentifiers(log, output, error);
    }
}
