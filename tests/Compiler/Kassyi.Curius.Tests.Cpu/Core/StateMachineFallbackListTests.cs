#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Kassyi.Curius.Tests.Shared.Helpers;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;
using Xunit;

namespace Kassyi.Curius.Tests.Cpu.Core;

[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class StateMachineFallbackListTests(ITestOutputHelper output)
{
    internal static bool IsManagedStackBuild() =>
        typeof(StateMachineFallbackListTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(static a => string.Equals(a.Key, "CuriusManagedBarrierModel", StringComparison.OrdinalIgnoreCase) &&
                             string.Equals(a.Value, "Stack", StringComparison.OrdinalIgnoreCase));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void StateMachineFallbacks_StackModelBuild_MatchesExpectedList()
    {
        var isNative = NativeStackTests.IsStackBuild();
        var isManaged = IsManagedStackBuild();
        Skip.IfNot(isNative || isManaged, "Runs only when CuriusNativeBarrierModel=Stack or CuriusManagedBarrierModel=Stack.");

#if CURIUS_NATIVE_STACK || CURIUS_MANAGED_STACK
        var generatedSource = Kassyi.Curius.Generated.CuriusStateMachineFallbacks.Source;
#else
        var generatedSource = string.Empty;
#endif
        var actualRows = ParseActualRows(generatedSource, isNative, isManaged);
        AssertSorted(actualRows);

        var expectedPath = RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Core", "StateMachineFallbacks.expected.txt");
        Assert.True(File.Exists(expectedPath), $"Missing expected fallback list: {expectedPath}");

        var expectedText = File.ReadAllText(expectedPath);
        var received = RenderReceived(expectedText, actualRows, isNative, isManaged);
        if (received != NormalizeLineEnds(expectedText))
        {
            var receivedPath = IrExpectedFiles.ReceivedPath("StateMachineFallbacks");
            File.WriteAllText(receivedPath, received);
            output.WriteLine("Received: " + receivedPath);
        }

        var expectedRows = ParseExpectedRows(expectedText, isNative, isManaged);
        AssertMatches(expectedRows, actualRows);
    }

    // mutant: RenderReceived that drops the rows of the model that was not built (the managed row is gone)
    // mutant: FindIssueTag that returns the first tag of a reason with several issues (the last row gets #11)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RenderReceived_NativeBuild_KeepsTheManagedRowsAndTagsNewRowsByReason()
    {
        const string expected = "# Header\nmanaged\tK.A\tCooperative\t#30\nnative\tK.A\tWarpLayout\t#11\n" +
                                "native\tK.B\tCooperative\t#10\nnative\tK.C\tWarpLayout\t#12\nnative\tK.Gone\tGridSync\t#13\n";
        List<(string Kind, string Method, string Reason)> actual =
        [
            ("native", "K.A", "WarpLayout"),
            ("native", "K.B", "Cooperative"),
            ("native", "K.BNew", "Cooperative"),
            ("native", "K.C", "WarpLayout"),
            ("native", "K.D", "Unlisted"),
            ("native", "K.E", "WarpLayout")
        ];

        var received = RenderReceived(expected, actual, isNative: true, isManaged: false);

        Assert.Equal(
            "# Header\nmanaged\tK.A\tCooperative\t#30\nnative\tK.A\tWarpLayout\t#11\nnative\tK.B\tCooperative\t#10\n" +
            "native\tK.BNew\tCooperative\t#10\nnative\tK.C\tWarpLayout\t#12\nnative\tK.D\tUnlisted\t#?\n" +
            "native\tK.E\tWarpLayout\t#?\n",
            received);
        Assert.False(IsValidIssueTag(UnknownIssueTag));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RenderReceived_RowsOfTheExpectedList_GivesTheSameFile()
    {
        var expected = File.ReadAllText(RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Core", "StateMachineFallbacks.expected.txt"));
        var rows = ParseExpectedRows(expected, isNative: true, isManaged: true);

        var received = RenderReceived(expected, rows, isNative: true, isManaged: true);

        Assert.NotEmpty(rows);
        Assert.Equal(NormalizeLineEnds(expected), received);
    }

    // The issue of a row whose reason no listed row has, or has under several issues: the list refuses it, so a person
    // names the issue before the row is accepted
    private const string UnknownIssueTag = "#?";

    /// <summary>
    /// The expected list as this build would write it: its comments, the listed rows of a model that was not built, and
    /// the rows of the build with the issue they are listed under (a new row: the one issue of its reason).
    /// </summary>
    private static string RenderReceived(string expectedText,
        List<(string Kind, string Method, string Reason)> actualRows, bool isNative, bool isManaged)
    {
        var listed = new List<((string Kind, string Method, string Reason) Row, string Issue)>();
        var text = new System.Text.StringBuilder();
        foreach (var rawLine in expectedText.AsSpan().EnumerateLines())
        {
            var line = rawLine.Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            if (line[0] == '#')
            {
                text.Append(line).Append('\n');
                continue;
            }

            var (kind, method, reason, issue) = SplitTabs(line, expectedColumns: 4);
            listed.Add(((kind, method, reason), issue));
        }

        var rows = listed.Where(entry => !(entry.Row.Kind == "native" ? isNative : isManaged)).ToList();
        rows.AddRange(actualRows.Select(row => (row, FindIssueTag(row, listed))));
        rows.Sort(static (left, right) => CompareRows(left.Row, right.Row));
        foreach (var (row, issue) in rows)
        {
            text.Append(FormatRow(row)).Append('\t').Append(issue).Append('\n');
        }

        return text.ToString();
    }

    private static string FindIssueTag((string Kind, string Method, string Reason) row,
        List<((string Kind, string Method, string Reason) Row, string Issue)> listed)
    {
        foreach (var entry in listed)
        {
            if (entry.Row == row)
            {
                return entry.Issue;
            }
        }

        var issues = listed
            .Where(entry => entry.Row.Kind == row.Kind && entry.Row.Reason == row.Reason)
            .Select(static entry => entry.Issue)
            .Distinct()
            .ToList();
        return issues.Count == 1 ? issues[0] : UnknownIssueTag;
    }

    private static string NormalizeLineEnds(string text)
    {
        var lines = new List<string>();
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            lines.Add(line.ToString());
        }

        return string.Join("\n", lines);
    }

    private static List<(string Kind, string Method, string Reason)> ParseActualRows(
        string source, bool isNative, bool isManaged)
    {
        var rows = new List<(string Kind, string Method, string Reason)>();
        foreach (var rawLine in source.AsSpan().EnumerateLines())
        {
            var line = rawLine.Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            var (kind, method, reason, issue) = SplitTabs(line, expectedColumns: 3);
            Assert.False(method.Length == 0 || reason.Length == 0, $"Empty method or reason in fallback row: '{line}'");
            _ = issue;

            if (string.Equals(kind, "native", StringComparison.Ordinal))
            {
                Assert.True(isNative, $"Unexpected native fallback in non-native-stack build: '{line}'");
            }
            else if (string.Equals(kind, "managed", StringComparison.Ordinal))
            {
                Assert.True(isManaged, $"Unexpected managed fallback in non-managed-stack build: '{line}'");
            }
            else
            {
                Assert.Fail($"Unknown fallback kind '{kind}' in row: '{line}'");
            }

            rows.Add((kind, method, reason));
        }

        return rows;
    }

    private static List<(string Kind, string Method, string Reason)> ParseExpectedRows(
        string text, bool isNative, bool isManaged)
    {
        var rows = new List<(string Kind, string Method, string Reason)>();
        foreach (var rawLine in text.AsSpan().EnumerateLines())
        {
            var line = rawLine.Trim();
            if (line.IsEmpty || line[0] == '#')
            {
                continue;
            }

            var (kind, method, reason, issue) = SplitTabs(line, expectedColumns: 4);
            Assert.False(method.Length == 0 || reason.Length == 0, $"Empty method or reason in expected row: '{line}'");
            Assert.True(IsValidIssueTag(issue.AsSpan()), $"Expected #<issue> tag in expected row '{line}', found '{issue}'.");

            if (string.Equals(kind, "native", StringComparison.Ordinal))
            {
                if (isNative)
                {
                    rows.Add((kind, method, reason));
                }
            }
            else if (string.Equals(kind, "managed", StringComparison.Ordinal))
            {
                if (isManaged)
                {
                    rows.Add((kind, method, reason));
                }
            }
            else
            {
                Assert.Fail($"Unknown expected kind '{kind}' in row: '{line}'");
            }
        }

        return rows;
    }

    private static (string Col0, string Col1, string Col2, string Col3) SplitTabs(
        ReadOnlySpan<char> line, int expectedColumns)
    {
        var count = 0;
        var col0 = string.Empty;
        var col1 = string.Empty;
        var col2 = string.Empty;
        var col3 = string.Empty;
        foreach (var part in line.Split('\t'))
        {
            switch (count)
            {
                case 0:
                    col0 = line[part].ToString();
                    break;
                case 1:
                    col1 = line[part].ToString();
                    break;
                case 2:
                    col2 = line[part].ToString();
                    break;
                case 3:
                    col3 = line[part].ToString();
                    break;
            }

            count++;
        }

        Assert.Equal(expectedColumns, count);
        return (col0, col1, col2, col3);
    }

    private static bool IsValidIssueTag(ReadOnlySpan<char> tag)
    {
        if (tag.Length < 2 || tag[0] != '#')
        {
            return false;
        }

        for (var i = 1; i < tag.Length; i++)
        {
            if (!char.IsAsciiDigit(tag[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static void AssertSorted(List<(string Kind, string Method, string Reason)> actualRows)
    {
        for (var i = 1; i < actualRows.Count; i++)
        {
            Assert.True(
                CompareRows(actualRows[i - 1], actualRows[i]) <= 0,
                $"Fallback rows are not sorted at index {i}: '{FormatRow(actualRows[i - 1])}' before '{FormatRow(actualRows[i])}'.");
        }
    }

    private static int CompareRows(
        (string Kind, string Method, string Reason) left,
        (string Kind, string Method, string Reason) right)
    {
        var kindCmp = StringComparer.Ordinal.Compare(left.Kind, right.Kind);
        if (kindCmp != 0)
        {
            return kindCmp;
        }

        var methodCmp = StringComparer.Ordinal.Compare(left.Method, right.Method);
        return methodCmp != 0 ? methodCmp : StringComparer.Ordinal.Compare(left.Reason, right.Reason);
    }

    private static void AssertMatches(
        List<(string Kind, string Method, string Reason)> expectedRows,
        List<(string Kind, string Method, string Reason)> actualRows)
    {
        expectedRows.Sort(CompareRows);
        var expectedCounts = CountRows(expectedRows);
        var actualCounts = CountRows(actualRows);

        var unexpected = new List<string>();
        foreach (var (line, count) in actualCounts)
        {
            expectedCounts.TryGetValue(line, out var expCount);
            for (var i = expCount; i < count; i++)
            {
                unexpected.Add(line);
            }
        }

        var stale = new List<string>();
        foreach (var (line, count) in expectedCounts)
        {
            actualCounts.TryGetValue(line, out var actCount);
            for (var i = actCount; i < count; i++)
            {
                stale.Add(line);
            }
        }

        if (unexpected.Count == 0 && stale.Count == 0)
        {
            return;
        }

        var lines = new List<string>();
        if (unexpected.Count > 0)
        {
            lines.Add($"Unexpected state-machine fallbacks ({unexpected.Count}):");
            foreach (var item in unexpected)
            {
                lines.Add($"  + {item}");
            }
        }

        if (stale.Count > 0)
        {
            lines.Add($"Stale entries in StateMachineFallbacks.expected.txt ({stale.Count}):");
            foreach (var item in stale)
            {
                lines.Add($"  - {item}");
            }
        }

        Assert.Fail(string.Join(Environment.NewLine, lines));
    }

    private static Dictionary<string, int> CountRows(List<(string Kind, string Method, string Reason)> rows)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var line = FormatRow(row);
            counts[line] = counts.TryGetValue(line, out var existing) ? existing + 1 : 1;
        }

        return counts;
    }

    private static string FormatRow((string Kind, string Method, string Reason) row) =>
        $"{row.Kind}\t{row.Method}\t{row.Reason}";
}
