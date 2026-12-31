namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>The kernels of a matrix run and their results. Later steps of the run add cells to those of the table.</summary>
/// <param name="run">Builds and runs kernels and returns one result for each.</param>
internal sealed class MatrixSession(Func<IReadOnlyList<MatrixKernel>, IReadOnlyList<MatrixResult>> run)
{
    private readonly List<MatrixResult> _results = [];

    /// <summary>The number of cells so far, which is also the number of the next cell unless the table left some
    /// out.</summary>
    internal int Cells { get; private set; }

    /// <summary>The number of kernels so far.</summary>
    internal int Kernels { get; private set; }

    /// <summary>The results of all kernels so far.</summary>
    internal IReadOnlyList<MatrixResult> Results => _results;

    // Above every number of the table, also when only a part of it ran
    private int NextCell { get; set; }

    /// <summary>Runs <paramref name="kernels"/>, which belong to <paramref name="cells"/> cells of the table.</summary>
    internal void Run(IReadOnlyList<MatrixKernel> kernels, int cells)
    {
        Cells += cells;
        Kernels += kernels.Count;
        foreach (var kernel in kernels)
        {
            NextCell = Math.Max(NextCell, kernel.Cell + 1);
        }

        _results.AddRange(run(kernels));
    }

    /// <summary>Runs one kernel for each of <paramref name="rows"/>, each as a cell of its own.</summary>
    internal void RunMore(IReadOnlyList<(int[] Values, bool IsStack)> rows)
    {
        var kernels = new List<MatrixKernel>(rows.Count);
        foreach (var (values, isStack) in rows)
        {
            kernels.Add(new MatrixKernel(NextCell + kernels.Count, values, isStack));
        }

        Run(kernels, kernels.Count);
    }

    /// <summary>Runs both kernels of each of <paramref name="cells"/>.</summary>
    internal void RunPinned(IReadOnlyList<int[]> cells)
    {
        var kernels = new List<MatrixKernel>(cells.Count * 2);
        for (int cell = 0; cell < cells.Count; cell++)
        {
            kernels.Add(new MatrixKernel(NextCell + cell, cells[cell], IsStack: false));
            kernels.Add(new MatrixKernel(NextCell + cell, cells[cell], IsStack: true));
        }

        Run(kernels, cells.Count);
    }
}
