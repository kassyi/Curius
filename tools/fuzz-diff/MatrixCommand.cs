using System.Globalization;
using System.Text.Json.Nodes;
using Kassyi.Curius.Compiler.NativeApi;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>
/// Implements <c>fuzz-diff matrix</c>: it combines the axes of <see cref="MatrixAxes"/> so that every pair (or triple)
/// of values appears in a kernel, and compares each kernel with C# on the managed and native CPU paths.
/// </summary>
public sealed class MatrixCommand : IFuzzCommand
{
    internal const string HelpText =
        """
        Usage: just fuzz-matrix [options]
               dotnet run --project tools/fuzz-diff -- matrix [options]

          --strength <1..4>        Axes per covered combination: 2 covers every pair, 3 every triple (default: 2).
          --seed <seed>            Seed of the covering array (default: 1).
          --only <filter>          Keep the cells with these values: form=tuple+call,split=barrier-before
                                   (a + joins values of an axis, a comma joins axes).
          --range <from>..<to>     Keep the cells with these numbers, the end excluded.
          --cells <values>         Run the cells with every combination of these values instead of a table, such as
                                   form=tuple+call,split=barrier-before; the other axes have their plainest value.
          --causes, --no-causes    Add up to 600 cells per kind of failure to settle its causes (default: only for the
                                   whole table of strength 3 or more).
          --list                   Print the cells and stop.
          --work-dir <dir>         Workspace directory (default: tmp/differential-fuzz/matrix); two runs at the same
                                   time need two directories.
          --repo-root <dir>        Root of the working tree whose compiler is tested (default: current directory).
          --help, -h               Show this help.

          Each cell runs twice, as [GpuKernel] and as [GpuKernel(CpuExecutionModel.Stack)]. matrix-expected.yml lists
          the known failures. Exit codes: 0 nothing new, 1 a new failure, an entry that no longer fails, a cell without
          a result or no comparison at all, 2 usage error.
        """;

    private static readonly Dictionary<string, FuzzOptionSpec> s_options = FuzzOptionTable.CreateTable(
        new("--strength", FuzzOptionTable.Value(ParseStrength)),
        new("--seed", FuzzOptionTable.Value(FuzzOptionTable.ParseFuzzSeed)),
        new("--only", FuzzOptionTable.Value(static (v, text) => MatrixAxes.TryParseFilter(text, v.MatrixFilter))),
        new("--range", FuzzOptionTable.Value(ParseRange)),
        new("--cells", FuzzOptionTable.Value(static (v, text) => MatrixAxes.TryParseFilter(text, v.MatrixCells))),
        new("--causes", FuzzOptionTable.Flag(static v => v.MatrixCauses = true)),
        new("--no-causes", FuzzOptionTable.Flag(static v => v.MatrixCauses = false)),
        new("--list", FuzzOptionTable.Flag(static v => v.MatrixList = true)),
        new("--work-dir", FuzzOptionTable.Value(FuzzOptionSetters.ParseWorkDir)),
        new("--repo-root", FuzzOptionTable.Value(FuzzOptionSetters.ParseRepoRoot)));

    /// <summary>Gets the singleton command instance.</summary>
    public static MatrixCommand Instance { get; } = new();

    /// <inheritdoc/>
    public string Name => "matrix";

    /// <inheritdoc/>
    int IFuzzCommand.Run(ReadOnlySpan<string> args)
    {
        var values = new FuzzOptionValues();
        if (!FuzzOptionTable.TryParse(args, s_options, values, out bool showHelp, out string? error))
        {
            Console.Error.WriteLine($"fuzz-diff matrix: {error}");
            Console.Error.WriteLine(HelpText);
            return 2;
        }

        if (showHelp)
        {
            Console.Out.WriteLine(HelpText);
            return 0;
        }

        try
        {
            return Execute(values);
        }
        catch (Exception ex) when (ex is KernelBatchAbortException or InvalidDataException or NativeApiReadException)
        {
            Console.Error.WriteLine($"fuzz-diff matrix: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Builds the covering array of the matrix. At strength 3 it also holds every form with every indexed place and
    /// every split point when the later operand moves the index (strength 4 holds them anyway): C# selects the element
    /// before it evaluates that operand, and a path that breaks this rule shows it only when all four values meet.
    /// </summary>
    internal static CoveringArray BuildArray(int strength, ulong seed)
    {
        var sizes = MatrixAxes.Sizes;
        int[] location =
            [(int)MatrixAxisId.Form, (int)MatrixAxisId.Place, (int)MatrixAxisId.Later, (int)MatrixAxisId.Split];
        return strength == 3
            ? CoveringArray.Build(
                sizes,
                strength,
                seed,
                MatrixConstraints.AreCompatible,
                (location, static row => MatrixAxes.Value(row, MatrixAxisId.Later) == MatrixAxes.MoveIndex &&
                    MatrixAxes.Value(row, MatrixAxisId.Split) != MatrixAxes.NoSplit))
            : CoveringArray.Build(sizes, strength, seed, MatrixConstraints.AreCompatible);
    }

    /// <summary>
    /// Returns every cell whose values are in <paramref name="values"/>, with the plainest value on the other axes.
    /// Returns an error message when a cell breaks a constraint.
    /// </summary>
    internal static string? TryListCells(IReadOnlyDictionary<int, HashSet<int>> values, List<int[]> cells)
    {
        cells.Add(new int[MatrixAxes.All.Count]);
        foreach (var (axis, set) in values)
        {
            var next = new List<int[]>();
            foreach (int[] cell in cells)
            {
                foreach (int value in new SortedSet<int>(set))
                {
                    int[] changed = (int[])cell.Clone();
                    changed[axis] = value;
                    next.Add(changed);
                }
            }

            cells.Clear();
            cells.AddRange(next);
        }

        foreach (int[] cell in cells)
        {
            if (MatrixConstraints.Find(cell) is { } constraint)
            {
                return $"No kernel for {MatrixAxes.Describe(cell)}: {constraint.Reason}.";
            }
        }

        return null;
    }

    /// <summary>Reads <c>matrix-expected.yml</c>.</summary>
    internal static List<MatrixExpectation> LoadExpectations(string text)
    {
        var expectations = new List<MatrixExpectation>();
        if (YamlSubsetParser.Parse(text) is not YamlMapping root ||
            !root.TryGetValue("entries", out var list) ||
            list is not YamlSequence items)
        {
            throw new InvalidDataException("matrix-expected.yml must hold a list 'entries'.");
        }

        foreach (var node in items.Items)
        {
            if (node is not YamlMapping item ||
                !item.TryGetScalar("kind", out var kindName) ||
                !item.TryGetScalar("code", out var code) ||
                !item.TryGetScalar("reference", out var reference) ||
                !item.TryGetScalar("cells", out var cells))
            {
                throw new InvalidDataException(
                    $"matrix-expected.yml({node.Line}): an entry needs kind, code, reference and cells.");
            }

            var kind = kindName switch
            {
                "mismatch" => MatrixOutcome.Mismatch,
                "diagnostic" => MatrixOutcome.UnexpectedDiagnostic,
                "managed-build" => MatrixOutcome.ManagedBuildFailure,
                "native-build" => MatrixOutcome.NativeBuildFailure,
                _ => throw new InvalidDataException($"matrix-expected.yml({node.Line}): unknown kind '{kindName}'."),
            };
            bool? onStack = !item.TryGetScalar("lowering", out var lowering) ? null : lowering switch
            {
                "stack" => true,
                "state-machine" => false,
                _ => throw new InvalidDataException(
                    $"matrix-expected.yml({node.Line}): unknown lowering '{lowering}'."),
            };

            var filter = new Dictionary<int, HashSet<int>>();
            if (MatrixAxes.TryParseFilter(cells, filter) is { } error)
            {
                throw new InvalidDataException($"matrix-expected.yml({node.Line}): {error}");
            }

            expectations.Add(new MatrixExpectation(kind, code, reference, filter, onStack));
        }

        return expectations;
    }

    private static int Execute(FuzzOptionValues values)
    {
        string repoRoot = Path.GetFullPath(values.RepoRoot ?? Directory.GetCurrentDirectory());
        string workDir = Path.GetFullPath(
            values.WorkDir ?? Path.Combine("tmp", "differential-fuzz", "matrix"), repoRoot);
        var expectations = LoadExpectations(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "matrix-expected.yml")));
        CoveringArray array;
        if (values.MatrixCells.Count == 0)
        {
            array = BuildArray(values.MatrixStrength, values.FuzzSeed);
        }
        else
        {
            var listed = new List<int[]>();
            if (TryListCells(values.MatrixCells, listed) is { } error)
            {
                throw new InvalidDataException(error);
            }

            array = new CoveringArray(listed, [], 0);
        }

        var kernels = new List<MatrixKernel>();
        int cells = 0;
        for (int cell = 0; cell < array.Rows.Count; cell++)
        {
            if (cell < values.MatrixFrom || cell >= values.MatrixTo ||
                !MatrixAxes.Matches(array.Rows[cell], values.MatrixFilter))
            {
                continue;
            }

            cells++;
            kernels.Add(new MatrixKernel(cell, array.Rows[cell], IsStack: false));
            kernels.Add(new MatrixKernel(cell, array.Rows[cell], IsStack: true));
        }

        Console.Out.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"[fuzz-matrix] strength {values.MatrixStrength}, seed {values.FuzzSeed}: " +
            $"{array.CoveredTuples} combinations in {array.Rows.Count} cells, " +
            $"{array.InfeasibleTuples} combinations excluded; {cells} cells selected"));
        foreach (var constraint in MatrixConstraints.All)
        {
            Console.Out.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"[fuzz-matrix]   excluded: {MatrixConstraints.CountPairs(constraint)} pairs, {constraint.Reason}"));
        }

        if (values.MatrixList)
        {
            for (int i = 0; i < kernels.Count; i += 2)
            {
                Console.Out.WriteLine($"{kernels[i].Cell} {MatrixAxes.Describe(kernels[i].Values)}");
            }

            return 0;
        }

        Directory.CreateDirectory(workDir);
        var runner = new MatrixRunner(repoRoot, workDir);
        var session = new MatrixSession(runner.Run);
        session.Run(kernels, cells);
        bool isWholeTable = cells == array.Rows.Count && values.MatrixCells.Count == 0;
        var coverage = isWholeTable
            ? MatrixCoverage.Extend(
                session, array.Combinations, MatrixAxes.Sizes, MatrixConstraints.AreCompatible, values.FuzzSeed)
            : null;
        var causes = values.MatrixCauses ?? (isWholeTable && values.MatrixStrength >= 3)
            ? MatrixCauses.Settle(session, MatrixAxes.Sizes, MatrixConstraints.AreCompatible, values.FuzzSeed)
            : null;
        var tally = new MatrixTally(session.Cells, session.Kernels, session.Results, expectations, isWholeTable);
        WriteResults(Path.Combine(workDir, "results.jsonl"), tally);
        string report = MatrixReport.Render(tally, coverage, causes, runner.BatchesAtBuildLimit);
        File.WriteAllText(Path.Combine(workDir, "report.txt"), report, FuzzJson.Utf8NoBom);
        Console.Out.WriteLine(report);
        Console.Out.WriteLine($"[fuzz-matrix] results: {workDir}");
        return tally.ExitCode;
    }

    private static void WriteResults(string path, MatrixTally tally)
    {
        File.Delete(path);
        foreach (var result in tally.Results)
        {
            FuzzJson.AppendLine(path, new JsonObject
            {
                ["cell"] = result.Kernel.Cell,
                ["model"] = result.Kernel.Model,
                ["values"] = MatrixAxes.Describe(result.Kernel.Values),
                ["outcome"] = result.Outcome.ToString(),
                ["code"] = result.Code,
                ["detail"] = result.Detail,
                ["ranOnStack"] = result.RanOnStack,
                ["reference"] = tally.Find(result)?.Reference,
            });
        }
    }

    private static string? ParseStrength(FuzzOptionValues values, string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int strength) ||
            strength is < 1 or > 4)
        {
            return "--strength requires an integer in [1, 4].";
        }

        values.MatrixStrength = strength;
        return null;
    }

    private static string? ParseRange(FuzzOptionValues values, string value)
    {
        int dots = value.IndexOf("..", StringComparison.Ordinal);
        if (dots < 0 ||
            !int.TryParse(value.AsSpan(0, dots), NumberStyles.None, CultureInfo.InvariantCulture, out int from) ||
            !int.TryParse(value.AsSpan(dots + 2), NumberStyles.None, CultureInfo.InvariantCulture, out int to) ||
            to <= from)
        {
            return "--range requires <from>..<to> with from < to.";
        }

        (values.MatrixFrom, values.MatrixTo) = (from, to);
        return null;
    }
}
