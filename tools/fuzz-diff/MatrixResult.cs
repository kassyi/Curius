namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>What happened to a kernel of the matrix, from the best to the worst.</summary>
internal enum MatrixOutcome
{
    /// <summary>Every path gave the value of the oracle.</summary>
    Match,

    /// <summary>A diagnostic that <c>matrix-expected.yml</c> lists.</summary>
    ExpectedDiagnostic,

    /// <summary>A path gave another value, threw, crashed or hung.</summary>
    Mismatch,

    /// <summary>A diagnostic that <c>matrix-expected.yml</c> does not list.</summary>
    UnexpectedDiagnostic,

    /// <summary>The C# that the compiler generated for the managed path does not build, without a diagnostic. The
    /// native build comes after it, so it says nothing about the native path.</summary>
    ManagedBuildFailure,

    /// <summary>The native build failed without a diagnostic of the compiler.</summary>
    NativeBuildFailure,

    /// <summary>No result: the oracle failed, or the batch could not be built. Not one of the categories, so the
    /// sum check fails.</summary>
    NotCompared,
}

/// <summary>The result of one kernel.</summary>
/// <param name="Kernel">The kernel.</param>
/// <param name="Outcome">The outcome.</param>
/// <param name="Code">The error code of a build failure; for a mismatch the failing paths and all wrong columns, such as
/// <c>managed+native log+value</c>, or <c>crash</c> or <c>hang</c>.</param>
/// <param name="Detail">The values or the message.</param>
/// <param name="RanOnStack">Whether the kernel ran on a stack; for an <c>Auto</c> kernel this repeats the comparison of
/// the <c>Stack</c> kernel of the same cell. <see langword="null"/> when no comparison came back to tell: the kernel
/// did not build, or it crashed or hung.</param>
internal sealed record MatrixResult(
    MatrixKernel Kernel,
    MatrixOutcome Outcome,
    string Code = "",
    string Detail = "",
    bool? RanOnStack = null);

/// <summary>An entry of <c>matrix-expected.yml</c>: cells that are known to fail.</summary>
/// <param name="Kind">The outcome the cells have.</param>
/// <param name="Code">The <see cref="MatrixResult.Code"/> the cells have, so that another failure of them is new.</param>
/// <param name="Reference">The issue or the section of the specification.</param>
/// <param name="Cells">The allowed values per axis; an axis that is not named allows every value.</param>
/// <param name="OnStack">Whether only kernels that ran on a stack are known to fail, or only the others;
/// <see langword="null"/> for both.</param>
/// <param name="AsksForStack">Whether only kernels that ask for a stack are known to fail, or only the others;
/// <see langword="null"/> for both. A kernel that does not build never ran, so <paramref name="OnStack"/> cannot tell.
/// </param>
internal sealed record MatrixExpectation(
    MatrixOutcome Kind,
    string Code,
    string Reference,
    IReadOnlyDictionary<int, HashSet<int>> Cells,
    bool? OnStack = null,
    bool? AsksForStack = null)
{
    /// <summary>Whether this entry accounts for <paramref name="result"/>.</summary>
    internal bool Covers(MatrixResult result) =>
        Normalize(result.Outcome) == Kind &&
        string.Equals(Code, result.Code, StringComparison.Ordinal) &&
        IsAbout(result);

    /// <summary>Whether <paramref name="result"/> is of a kernel this entry describes, whatever its outcome.</summary>
    internal bool IsAbout(MatrixResult result) =>
        (OnStack is null || OnStack == result.RanOnStack) &&
        (AsksForStack is null || AsksForStack == result.Kernel.IsStack) &&
        MatrixAxes.Matches(result.Kernel.Values, Cells);

    // The file says "diagnostic"; whether one is expected is what the entry decides
    private static MatrixOutcome Normalize(MatrixOutcome outcome) =>
        outcome == MatrixOutcome.ExpectedDiagnostic ? MatrixOutcome.UnexpectedDiagnostic : outcome;
}

/// <summary>Counts the outcomes of a run and decides its exit code.</summary>
internal sealed class MatrixTally
{
    // The column that MatrixBatchProgram names for a path that threw
    private const string ExceptionColumn = "exception";

    private readonly SortedDictionary<int, MatrixOutcome> _cells = [];
    private readonly IReadOnlyList<MatrixExpectation> _expectations;

    /// <summary>Counts <paramref name="results"/>, the kernels of <paramref name="generatedCells"/> cells.</summary>
    /// <param name="generatedCells">The number of generated cells.</param>
    /// <param name="generatedKernels">The number of generated kernels.</param>
    /// <param name="results">One result per kernel.</param>
    /// <param name="expectations">The known failures.</param>
    /// <param name="isWholeArray">Whether every cell of the array ran. A part may leave out the cells of a known failure
    /// that fail, so it says nothing about a fix.</param>
    internal MatrixTally(
        int generatedCells,
        int generatedKernels,
        IReadOnlyList<MatrixResult> results,
        IReadOnlyList<MatrixExpectation> expectations,
        bool isWholeArray = true)
    {
        GeneratedCells = generatedCells;
        LostKernels = generatedKernels - results.Count;
        _expectations = expectations;
        var resolved = new List<MatrixResult>(results.Count);
        foreach (var result in results)
        {
            bool isKnown = IsKnown(result);
            var final = isKnown && result.Outcome == MatrixOutcome.UnexpectedDiagnostic
                ? result with { Outcome = MatrixOutcome.ExpectedDiagnostic }
                : result;
            resolved.Add(final);
            if (final.Outcome != MatrixOutcome.Match && !isKnown)
            {
                NewFailures++;
            }

            int cell = result.Kernel.Cell;
            _cells[cell] = _cells.TryGetValue(cell, out var worst) && worst > final.Outcome ? worst : final.Outcome;
        }

        Results = resolved;
        foreach (var expectation in expectations)
        {
            if (isWholeArray && IsStale(expectation))
            {
                Stale.Add(expectation);
            }
        }
    }

    /// <summary>The number of generated cells.</summary>
    internal int GeneratedCells { get; }

    /// <summary>The generated kernels without a result.</summary>
    internal int LostKernels { get; }

    /// <summary>The results, with the listed diagnostics marked as expected.</summary>
    internal IReadOnlyList<MatrixResult> Results { get; }

    /// <summary>The failing kernels that no entry accounts for.</summary>
    internal int NewFailures { get; }

    /// <summary>The entries whose cells ran and no longer fail.</summary>
    internal List<MatrixExpectation> Stale { get; } = [];

    /// <summary>The cells that were compared with the oracle.</summary>
    internal int ComparedCells => Count(MatrixOutcome.Match) + Count(MatrixOutcome.Mismatch);

    /// <summary>The generated cells that are in none of the categories.</summary>
    internal int UnaccountedCells =>
        GeneratedCells - ComparedCells - Count(MatrixOutcome.ExpectedDiagnostic) -
        Count(MatrixOutcome.UnexpectedDiagnostic) - Count(MatrixOutcome.ManagedBuildFailure) -
        Count(MatrixOutcome.NativeBuildFailure);

    /// <summary>
    /// 0 when every generated cell is accounted for, at least one was compared, and every failure is a listed one that
    /// still fails; otherwise 1.
    /// </summary>
    internal int ExitCode =>
        ComparedCells == 0 || UnaccountedCells != 0 || LostKernels != 0 || NewFailures > 0 || Stale.Count > 0 ? 1 : 0;

    /// <summary>Returns the number of cells whose worst kernel has <paramref name="outcome"/>.</summary>
    internal int Count(MatrixOutcome outcome)
    {
        int count = 0;
        foreach (var worst in _cells.Values)
        {
            count += worst == outcome ? 1 : 0;
        }

        return count;
    }

    /// <summary>Returns the entry that accounts for <paramref name="result"/>, or <see langword="null"/>.</summary>
    internal MatrixExpectation? Find(MatrixResult result)
    {
        foreach (var expectation in _expectations)
        {
            if (expectation.Covers(result))
            {
                return expectation;
            }
        }

        return null;
    }

    private bool IsKnown(MatrixResult result) => Find(result) is not null;

    // An issue can show in more than one way, each with an entry of its own, and a run need not see all of them. So an
    // entry is stale only when a kernel of its cells got past the failure and none of them fails in any way that the
    // entries of its issue list.
    private bool IsStale(MatrixExpectation expectation)
    {
        bool isPast = false;
        foreach (var result in Results)
        {
            if (!expectation.IsAbout(result))
            {
                continue;
            }

            isPast |= IsPast(result, expectation);
            foreach (var other in _expectations)
            {
                if (string.Equals(other.Reference, expectation.Reference, StringComparison.Ordinal) &&
                    (other.Covers(result) || IsWider(result, other)))
                {
                    return false;
                }
            }
        }

        return isPast;
    }

    // Whether the kernel got far enough to show that a failure of this kind is gone. An error in the generated C# hides
    // the diagnostics of the analyzers and a diagnostic hides that error, so neither says anything about the other
    private static bool IsPast(MatrixResult result, MatrixExpectation expectation) => expectation.Kind switch
    {
        MatrixOutcome.Mismatch => result.Outcome == MatrixOutcome.Match ||
            (result.Outcome == MatrixOutcome.Mismatch && ShowsValues(result.Code)),
        MatrixOutcome.NativeBuildFailure => result.Outcome is MatrixOutcome.Match or MatrixOutcome.Mismatch,
        _ => result.Outcome is MatrixOutcome.Match or MatrixOutcome.Mismatch ||
            (result.Outcome == MatrixOutcome.NativeBuildFailure && result.Code != KernelBuildError.Unlocated),
    };

    // Whether the kernel is one of the entry and shows all that the entry lists, and more. Its code is a new failure,
    // but the listed one is not gone
    private static bool IsWider(MatrixResult result, MatrixExpectation expectation) =>
        expectation.Kind == MatrixOutcome.Mismatch && result.Outcome == MatrixOutcome.Mismatch &&
        expectation.IsAbout(result) && Includes(result.Code, expectation.Code);

    // Whether each path gave its values, so that a listed path or column that the code lacks is right. A crash or a hang
    // has no columns and hides what was compared. IsWider tells a code that lacks none
    private static bool ShowsValues(string code) =>
        TryReadMismatch(code, out _, out var columns) && !columns.Contains(ExceptionColumn);

    // Whether every path and column of the listed code is wrong in this one too
    private static bool Includes(string code, string listed) =>
        TryReadMismatch(code, out var paths, out var columns) &&
        TryReadMismatch(listed, out var listedPaths, out var listedColumns) &&
        listedPaths.IsSubsetOf(paths) && listedColumns.IsSubsetOf(columns);

    // Reads "managed+native log+value"
    private static bool TryReadMismatch(string code, out HashSet<string> paths, out HashSet<string> columns)
    {
        int space = code.IndexOf(' ', StringComparison.Ordinal);
        bool isMismatch = space > 0 && space == code.LastIndexOf(' ');
        paths = isMismatch ? ReadNames(code.AsSpan(0, space)) : [];
        columns = isMismatch ? ReadNames(code.AsSpan(space + 1)) : [];
        return isMismatch;
    }

    private static HashSet<string> ReadNames(ReadOnlySpan<char> names)
    {
        var read = new HashSet<string>(StringComparer.Ordinal);
        foreach (Range range in names.Split('+'))
        {
            read.Add(names[range].ToString());
        }

        return read;
    }
}
