#nullable enable

using System.Linq;
using Kassyi.Curius.Tests.Shared.Differential;
using Microsoft.CodeAnalysis;

namespace Kassyi.Curius.Tools.FuzzDiff.Tests;

/// <summary>Tests of <c>fuzz-diff matrix</c>: the covering array, the cells and their oracle twins, the counts and exit
/// code of a run, the kernels that build errors belong to, and the grouping of failures.</summary>
public sealed class MatrixTests
{
    // Reads the output of batch programs only; it builds and runs nothing
    private static readonly MatrixRunner s_runner = new(string.Empty, string.Empty);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void BuildArray_EveryStrength_CoversEveryFeasibleCombination(int strength)
    {
        var array = MatrixCommand.BuildArray(strength, seed: 1);
        var expected = FeasibleCombinations(strength);

        // mutant: Build() drops a row or marks a combination as covered that no row holds
        Assert.Empty(expected.Except(HeldCombinations(array.Rows, strength)));
        Assert.Equal(expected.Count + (strength == 3 ? 19 * 5 * 3 : 0), array.CoveredTuples);
        Assert.All(array.Rows, static row => Assert.True(IsFeasible(row)));

        // The check itself can fail: the last row was added for a combination that no row before it holds
        Assert.NotEmpty(expected.Except(HeldCombinations([.. array.Rows.SkipLast(1)], strength)));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void BuildArray_StrengthThree_HoldsEveryFormPlaceAndSplitOfAMovedIndex()
    {
        var held = MatrixCommand.BuildArray(3, 1).Rows
            .Where(static row => MatrixAxes.Value(row, MatrixAxisId.Later) == "index" &&
                MatrixAxes.Value(row, MatrixAxisId.Split) != "none")
            .Select(static row => (row[(int)MatrixAxisId.Form], row[(int)MatrixAxisId.Place], row[(int)MatrixAxisId.Split]))
            .Distinct();

        // 19 forms (a for header takes no split point), 5 indexed places, 3 split points
        // mutant: BuildArray() leaves out the extra axes
        Assert.Equal(19 * 5 * 3, held.Count());
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void BuildArray_SameSeed_GivesTheSameRows() =>
        Assert.Equal(MatrixCommand.BuildArray(2, 7).Rows, MatrixCommand.BuildArray(2, 7).Rows);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void BuildBatch_EveryPairOfValues_IsValidCSharp()
    {
        var kernels = MatrixCommand.BuildArray(2, 1).Rows
            .SelectMany(static (row, cell) => new[] { new MatrixKernel(cell, row, false), new MatrixKernel(cell, row, true) })
            .ToArray();

        var compilation = FuzzTestCompilationHelper.CreateCompilation(
            MatrixCellEmitter.BuildBatch(kernels).KernelsSource, "MatrixCells", OptimizationLevel.Debug, out _);

        // mutant: an axis value renders C# that does not compile, such as a missing helper for one type
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    // r and x were computed by hand for v = 7, evaluating the operands from left to right
    [Theory]
    [InlineData("form=binary", 98, 77, 0)]
    [InlineData("form=binary,split=barrier-before", 98, 77, 0)]
    [InlineData("form=binary,split=shuffle-value,mask=yes", 99, 77, 0)]
    [InlineData("form=call,later=add-assign", 9, 12, 0)]
    [InlineData("form=named-arguments,split=shuffle-after", 224, 77, 0)]
    [InlineData("form=tuple,first=increment", 98, 77, 0)]
    [InlineData("form=compound,later=add-assign", 0, 19, 0)]
    [InlineData("form=binary,place=array,later=index", 28, 347141, 0)]
    [InlineData("form=setter-initializer,first=log,split=barrier-before", 98, 77, 132)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void RenderTwin_OperandsInOrder_GivesTheHandComputedValue(string values, int r, int x, int order)
    {
        var kernel = new MatrixKernel(0, Cell(values), IsStack: false);
        var assembly = FuzzTestCompilationHelper.CompileToInMemoryAssembly(
            $"MatrixTwin{Guid.NewGuid():N}", MatrixCellEmitter.BuildBatch([kernel]).KernelsSource);
        var type = Assert.Single(assembly.GetTypes(), static t => t.Name == "FuzzBatchKernels");
        var twin = FuzzTestCompilationHelper.CreateKernelDelegate(type, FuzzSplitOracle.OracleName(kernel.Name));
        var shape = LaunchShapes.Grid1D(1, 32);
        int[] inA = [.. Enumerable.Repeat(7, shape.Rows)];
        int[] inB = new int[shape.Rows];
        int[] log = new int[shape.Rows];
        ulong[] checksum = new ulong[shape.Rows];

        SequentialOracle.RunEachThread(shape, ThreadOrder.Forward, () => twin(inA, inB, log, checksum));

        // mutant: BuildTwin() keeps a split point, or a form evaluates q before p
        Assert.All(checksum, actual => Assert.Equal((r, x), ((int)(actual >> 32), (int)actual)));
        Assert.All(log, actual => Assert.Equal(order, actual));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void MatrixTally_OutcomesOfARun_DecideTheExitCode()
    {
        var match = Result(0, "form=binary", MatrixOutcome.Match);
        var mismatch = Result(1, "form=tuple", MatrixOutcome.Mismatch, "Native");
        var diagnostic = Result(2, "form=with", MatrixOutcome.UnexpectedDiagnostic, "CURI0001");
        var known = MatrixCommand.LoadExpectations(
            """
            entries:
              - kind: mismatch
                code: Native
                lowering: state-machine
                reference: "a known mismatch"
                cells: form=tuple
              - kind: diagnostic
                code: CURI0001
                reference: "a known diagnostic"
                cells: form=with+call
            """);

        Assert.Equal(0, new MatrixTally(1, 1, [match], []).ExitCode);
        Assert.Equal(0, new MatrixTally(3, 3, [match, mismatch, diagnostic], known).ExitCode);

        // mutant: Covers() ignores the code or the lowering, so that another failure of a known cell passes
        Assert.Equal(1, new MatrixTally(2, 2, [match, mismatch with { Code = "crash" }], known).ExitCode);
        Assert.Equal(1, new MatrixTally(2, 2, [match, mismatch with { RanOnStack = true }], known).ExitCode);
        // mutant: ExitCode ignores new failures
        Assert.Equal(1, new MatrixTally(2, 2, [match, mismatch], []).ExitCode);
        Assert.Equal(1, new MatrixTally(2, 2, [match, diagnostic], []).ExitCode);
        // mutant: ExitCode ignores a run that compared nothing
        Assert.Equal(1, new MatrixTally(0, 0, [], []).ExitCode);
        Assert.Equal(1, new MatrixTally(1, 1, [diagnostic], [known[1]]).ExitCode);
        // mutant: a cell counts although one of its two kernels has no result
        Assert.Equal(1, new MatrixTally(1, 2, [match], []).ExitCode);
        // mutant: UnaccountedCells is not checked, so that a lost cell passes
        Assert.Equal(1, new MatrixTally(2, 2, [match], []).ExitCode);
        Assert.Equal(1, new MatrixTally(2, 2, [match, Result(1, "form=call", MatrixOutcome.NotCompared)], []).ExitCode);
        // mutant: a fixed entry of matrix-expected.yml stays unnoticed
        MatrixResult[] isFixed = [match, Result(1, "form=tuple", MatrixOutcome.Match)];
        Assert.Equal(1, new MatrixTally(2, 2, isFixed, [known[0]]).ExitCode);
        Assert.Equal(0, new MatrixTally(2, 2, isFixed, [known[0]], isWholeArray: false).ExitCode);
    }

    [Theory]
    [InlineData("mismatch\n    code: c\n    cells: form=tuple")]
    [InlineData("mismatch\n    reference: r\n    cells: form=tuple")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: form=nothing")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: \",\"")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: form=tuple\n    lowering: other")]
    [InlineData("other\n    code: c\n    reference: r\n    cells: form=tuple")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void LoadExpectations_IncompleteOrUnknownEntry_Throws(string text) =>
        // mutant: an unknown or missing value is skipped, so that the entry covers every cell
        Assert.Throws<InvalidDataException>(() => MatrixCommand.LoadExpectations("entries:\n  - kind: " + text));

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Locate_ErrorsOfNeighbouringKernels_BlamesOnlyTheRightOne()
    {
        var a = new MatrixKernel(12, Cell("form=binary"), IsStack: false);
        var b = new MatrixKernel(12, Cell("form=binary"), IsStack: true);
        string[] lines = [$"int v{a.Id};", "{", $"use(v{a.Id});", "}", $"int v{b.Id};", "broken", $"use(v{b.Id});"];
        (string Path, string[] Lines, bool IsNative)[] files = [("k.g.cpp", lines, true), ("k.cu.cs", lines, false)];

        var errors = KernelBuildErrors.Locate("k.g.cpp(6): error C2672: no overload", files, [a, b], out _);
        Assert.Equal(new KernelBuildError(true, "C2672", "no overload"), Assert.Single(errors).Value);
        // mutant: FindKernel() looks only at the lines above, or matches Cell00012A for Cell00012S
        Assert.Same(b, Assert.Single(errors).Key);
        Assert.Same(a, Assert.Single(KernelBuildErrors.Locate("k.g.cpp:2:1: error: bad", files, [a, b], out _)).Key);

        // An #error stops MSVC, a missing file stops g++
        errors = KernelBuildErrors.Locate("k.g.cpp(6): fatal error C1189: #error: no", files, [a, b], out _);
        Assert.Equal(new KernelBuildError(true, "C1189", "#error: no"), Assert.Single(errors).Value);
        Assert.Same(a, Assert.Single(KernelBuildErrors.Locate("k.g.cpp:2:1: fatal error: bad", files, [a, b], out _)).Key);

        // Line 4 lies between the two kernels
        Assert.Empty(KernelBuildErrors.Locate("k.g.cpp(4): error C2059: syntax", files, [a, b], out string? shared));
        Assert.Null(shared);
        Assert.Empty(KernelBuildErrors.Locate("k.cu.cs(4,1): error CS0103: name", files, [a, b], out shared));
        Assert.Equal("CS0103: name", shared);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Locate_FileOfErrorDirectives_BlamesEveryKernelThatCuriusCouldNotTranslate()
    {
        var a = new MatrixKernel(12, Cell("form=binary"), IsStack: false);
        var b = new MatrixKernel(12, Cell("form=binary"), IsStack: true);
        string[] source = [$"/*{a.Id}*/ bad; /*{a.Id}*/", "shared", $"/*{b.Id}*/ bad; /*{b.Id}*/"];
        string[] directives =
        [
            """#error "X:\\__dummy__\\k.cu.cs(1,9): CURI0109: no '\"M\"' here" """.TrimEnd(),
            """#error "X:\\__dummy__\\k.cu.cs(2,1): CURI0001: between the kernels" """.TrimEnd(),
            """#error "X:\\__dummy__\\k.cu.cs(3,9): CURI0110: other" """.TrimEnd(),
        ];
        (string Path, string[] Lines, bool IsNative)[] files =
            [(@"X:\__dummy__\k.cu.cs", source, false), ("k.g.cpp", directives, true)];

        // The C++ compiler names only the first directive, on a line without a kernel
        var errors = KernelBuildErrors.Locate("k.g.cpp(1): fatal error C1189: #error", files, [a, b], out string? shared);

        Assert.Null(shared);
        Assert.Equal(2, errors.Count);
        Assert.Equal(new KernelBuildError(true, "CURI0109", "no '\"M\"' here"), errors[a]);
        Assert.Equal(new KernelBuildError(true, "CURI0110", "other"), errors[b]);

        // g++ goes on after #error and reports the uses of what is not translated, in any order
        // mutant: the errors before or after the directive stay
        (string Path, string[] Lines, bool IsNative)[] withUses =
            [files[0], ("k.g.cpp", [$"use({a.Id});", directives[2], $"use({a.Id});"], true)];
        errors = KernelBuildErrors.Locate(
            "k.g.cpp:1:5: error: not declared\nk.g.cpp:2:2: error: #error \nk.g.cpp:3:5: error: not declared",
            withUses,
            [a, b],
            out _);
        Assert.Equal((b, "CURI0110"), (Assert.Single(errors).Key, Assert.Single(errors).Value.Code));

        // The C# build failed, so the C++ file is the one of an earlier build
        errors = KernelBuildErrors.Locate(@"X:\__dummy__\k.cu.cs(3,9): error CS0103: name", files, [a, b], out _);
        Assert.Equal(new KernelBuildError(false, "CS0103", "name"), Assert.Single(errors).Value);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void AddResults_LostAndForeignLines_KeepsEachResultWithItsKernel()
    {
        MatrixKernel[] kernels = [.. Enumerable.Range(0, 5).Select(static i => new MatrixKernel(i, Cell("form=binary"), true))];
        var results = new List<MatrixResult>();

        // The line of kernel 1 ran together with other output, and kernel 3 crashed
        int next = s_runner.AddResults(
            kernels,
            0,
            """
            {"index":0,"status":"match","compared":2,"stack":true}
            noise {"index":1,"status":"match","compared":2}
            {"message":"not a result"}
            {"index":9,"status":"match","compared":2}
            {"index":2,"status":"mismatch","code":"managed log","column":"log","expected":"1","actual":"2"}
            """,
            results);

        // mutant: AddResults() gives each line to the next kernel, so that kernel 1 takes the result of kernel 2
        Assert.Equal(3, next);
        Assert.Equal([0, 1, 2], results.Select(static r => r.Kernel.Cell));
        Assert.Equal(
            [MatrixOutcome.Match, MatrixOutcome.NotCompared, MatrixOutcome.Mismatch],
            results.Select(static r => r.Outcome));
        Assert.Equal("managed log", results[2].Code);
        // A match of one path alone is no comparison of both
        Assert.Equal(4, s_runner.AddResults(kernels, 3, """{"index":3,"status":"match","compared":1}""", results));
        Assert.Equal(MatrixOutcome.NotCompared, results[3].Outcome);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, false, nameof(MatrixOutcome.Match), "")]
    [InlineData(134, false, nameof(MatrixOutcome.Mismatch), "crash after the last result")]
    [InlineData(124, true, nameof(MatrixOutcome.Mismatch), "hang after the last result")]
    public void AddRun_ProcessEndsAfterEveryResult_FailsTheLastKernelUnlessItExitsWithZero(
        int status,
        bool timedOut,
        string outcome,
        string code)
    {
        MatrixKernel[] kernels = [new(0, Cell("form=binary"), true), new(1, Cell("form=binary"), true)];
        var results = new List<MatrixResult>();
        const string Output =
            """
            {"index":0,"status":"match","compared":2}
            {"index":1,"status":"match","compared":2}
            """;

        // mutant: AddRun() looks at the exit code only when a kernel has no result
        var run = new KernelProcessResult(status, timedOut, Output, "gone");
        Assert.Equal(2, s_runner.AddRun(kernels, 0, run, results));
        Assert.Equal([0, 1], results.Select(static r => r.Kernel.Cell));
        Assert.Equal([nameof(MatrixOutcome.Match), outcome], results.Select(static r => r.Outcome.ToString()));
        Assert.Equal(code, results[1].Code);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, false, nameof(MatrixOutcome.NotCompared), "no-output")]
    [InlineData(134, false, nameof(MatrixOutcome.Mismatch), "crash")]
    [InlineData(124, true, nameof(MatrixOutcome.Mismatch), "hang")]
    public void AddRun_ProcessEndsInsideAKernel_GoesOnAfterIt(
        int status,
        bool timedOut,
        string outcome,
        string code)
    {
        MatrixKernel[] kernels =
            [.. Enumerable.Range(0, 3).Select(static i => new MatrixKernel(i, Cell("form=binary"), true))];
        var results = new List<MatrixResult>();
        var run = new KernelProcessResult(status, timedOut, """{"index":0,"status":"match","compared":2}""", "gone");

        Assert.Equal(2, s_runner.AddRun(kernels, 0, run, results));
        Assert.Equal([nameof(MatrixOutcome.Match), outcome], results.Select(static r => r.Outcome.ToString()));
        Assert.Equal(code, results[1].Code);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Render_AutoKernelUnlikeItsStackTwin_IsReported()
    {
        var auto = new MatrixKernel(0, Cell("form=tuple,mask=yes"), IsStack: false);
        var stack = auto with { IsStack = true };
        var failure = new MatrixResult(auto, MatrixOutcome.Mismatch, "managed log", "log: 1", RanOnStack: true);

        // mutant: every Auto kernel that ran on a stack is left out of the groups
        string differs = MatrixReport.Render(new MatrixTally(1, 2, [failure, new(stack, MatrixOutcome.Match, RanOnStack: true)], []));
        Assert.Contains("Mismatch managed log, 1 kernels", differs, StringComparison.Ordinal);
        Assert.Contains(auto.Name, differs, StringComparison.Ordinal);

        string same = MatrixReport.Render(new MatrixTally(1, 2, [failure, failure with { Kernel = stack }], []));
        Assert.Contains("Mismatch managed log, 1 kernels", same, StringComparison.Ordinal);
        Assert.Contains("1 Auto kernels ran like", same, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void Find_TwoCauses_GivesTheSmallestCombinationOfEach()
    {
        int[][] rows = [.. from x in Enumerable.Range(0, 3) from y in Enumerable.Range(0, 3) from z in Enumerable.Range(0, 3) select new[] { x, y, z }];
        bool[] failed = [.. rows.Select(static r => r[0] == 2 || (r[1] == 1 && r[2] == 0))];

        var groups = MatrixCluster.Find(rows, failed);

        // mutant: a combination that a passing row holds is returned
        Assert.Equal(2, groups.Count);
        Assert.Equal([(0, 2)], groups[0].Values);
        Assert.Equal([(1, 1), (2, 0)], groups[1].Values);
        Assert.Empty(MatrixCluster.Find(rows, new bool[rows.Length]));
    }

    [Theory]
    [InlineData("--strength", "0")]
    [InlineData("--strength", "5")]
    [InlineData("--range", "5..5")]
    [InlineData("--range", "5")]
    [InlineData("--only", "form")]
    [InlineData("--only", "form=nothing")]
    [InlineData("--only", "nothing=call")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void MatrixCommand_InvalidOption_IsAUsageError(string option, string value) =>
        Assert.Equal(2, ((IFuzzCommand)MatrixCommand.Instance).Run([option, value]));

    private static int[] Cell(string values)
    {
        var filter = new Dictionary<int, HashSet<int>>();
        Assert.Null(MatrixAxes.TryParseFilter(values, filter));
        return [.. MatrixAxes.All.Select((_, axis) => filter.TryGetValue(axis, out var set) ? set.Single() : 0)];
    }

    private static MatrixResult Result(int cell, string values, MatrixOutcome outcome, string code = "") =>
        new(new MatrixKernel(cell, Cell(values), IsStack: true), outcome, code);

    // Every combination of the values of `strength` axes that some whole row can hold, found by going through all rows
    // of the axes that the constraints name and leaving out the others, which fit everything
    private static HashSet<string> FeasibleCombinations(int strength)
    {
        var sizes = MatrixAxes.All.Select(static a => a.Values.Count).ToArray();
        int[] bound = [(int)MatrixAxisId.Form, (int)MatrixAxisId.Place, (int)MatrixAxisId.First, (int)MatrixAxisId.Later, (int)MatrixAxisId.Split];
        var rows = new List<int[]> { new int[sizes.Length] };
        foreach (int axis in bound)
        {
            rows = [.. rows.SelectMany(row => Enumerable.Range(0, sizes[axis]).Select(value => With(row, axis, value)))];
        }

        rows.RemoveAll(static row => !IsFeasible(row));
        var held = new HashSet<string>();
        foreach (var axes in AxisSets(sizes.Length, strength))
        {
            var partial = rows.Select(row => axes.Select(a => bound.Contains(a) ? row[a] : 0).ToArray())
                .DistinctBy(static values => string.Join(',', values));
            foreach (int free in Enumerable.Range(0, axes.Length).Where(i => !bound.Contains(axes[i])))
            {
                partial = partial.SelectMany(p => Enumerable.Range(0, sizes[axes[free]]).Select(value => With(p, free, value)));
            }

            held.UnionWith(partial.Select(p => Text(axes, p)));
        }

        return held;
    }

    private static HashSet<string> HeldCombinations(IReadOnlyList<int[]> rows, int strength) =>
        [.. from axes in AxisSets(MatrixAxes.All.Count, strength) from row in rows select Text(axes, [.. axes.Select(a => row[a])])];

    private static IEnumerable<int[]> AxisSets(int count, int size) =>
        Enumerable.Range(0, 1 << count).Where(set => int.PopCount(set) == size)
            .Select(set => Enumerable.Range(0, count).Where(axis => (set >> axis & 1) != 0).ToArray());

    // The constraints written out a second time, by value name
    private static bool IsFeasible(int[] row)
    {
        string form = Value(MatrixAxisId.Form), place = Value(MatrixAxisId.Place), later = Value(MatrixAxisId.Later);
        return (form != "compound" || Value(MatrixAxisId.First) == "read") &&
            (form != "for-init" || Value(MatrixAxisId.Split) == "none") &&
            (later != "getter" || place != "fixed-buffer") &&
            (later != "index" || place is "array" or "pointer" or "span" or "inline-array" or "fixed-buffer");

        string Value(MatrixAxisId axis) => MatrixAxes.Value(row, axis);
    }

    private static int[] With(int[] row, int index, int value)
    {
        int[] copy = [.. row];
        copy[index] = value;
        return copy;
    }

    private static string Text(int[] axes, int[] values) => $"{string.Join(',', axes)}:{string.Join(',', values)}";
}
