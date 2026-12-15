using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Cuda;

namespace Kassyi.Curius.Compiler.Aot;

/// <summary>
/// The functions of a CUDA module whose register spills ptxas may report without a CURI5001 warning: the kernels under
/// <c>#pragma warning disable CURI5001</c> and the device functions that only those kernels reach.
/// </summary>
/// <remarks>
/// A device function that a kernel without the pragma also reaches keeps its warning: the pragma of one kernel does not
/// speak for the other. The build task compares whole names with the function that each ptxas line names
/// (<c>SpillSuppression</c> of <c>Kassyi.Curius.Compiler.Tasks</c>), reading them from the line that
/// <see cref="SpillSuppressionLine.Marker"/> starts at the top of the module.
/// </remarks>
internal static class SpillSuppressionPlan
{
    /// <summary>The names whose spills are not reported, sorted; empty when no kernel is under the pragma.</summary>
    public static ImmutableArray<string> Create(IReadOnlyList<KernelSpillScope> kernels)
    {
        var markedKernels = new HashSet<string>(StringComparer.Ordinal);
        kernels
            .AsStackEnumerable()
            .Where(static kernel => kernel.SuppressesSpill)
            .Select(static kernel => kernel.KernelName)
            .AddTo(markedKernels);
        var suppressed = new SortedSet<string>(markedKernels, StringComparer.Ordinal);
        AddReachedFunctions(kernels, true, suppressed);

        var reportedElsewhere = new HashSet<string>(StringComparer.Ordinal);
        AddReachedFunctions(kernels, false, reportedElsewhere);
        suppressed.ExceptWith(reportedElsewhere);
        suppressed.Remove(DeviceFunctionReach.UnknownFunctions);
        if (reportedElsewhere.Contains(DeviceFunctionReach.UnknownFunctions))
        {
            // A kernel without the pragma reaches functions the walk cannot name: only the marked kernels stay listed
            suppressed.IntersectWith(markedKernels);
        }

        return suppressed.ToImmutableArray();
    }

    /// <summary>The marker line for <paramref name="names"/>, or empty when there is none.</summary>
    public static string FormatLine(ImmutableArray<string> names) =>
        names.IsDefaultOrEmpty ? "" : SpillSuppressionLine.Marker + " " + string.Join(" ", names) + "\n";

    // The functions that the kernels with (or without) the pragma reach; a kernel whose transpilation failed has no
    // scope (default), whose names are not listed
    private static void AddReachedFunctions(IReadOnlyList<KernelSpillScope> kernels, bool underThePragma,
        ISet<string> names) =>
        kernels
            .AsStackEnumerable()
            .Where(underThePragma, static (kernel, marked) => kernel.SuppressesSpill == marked)
            .Where(static kernel => !kernel.ReachedFunctions.IsDefaultOrEmpty)
            .SelectMany(static kernel => kernel.ReachedFunctions
                .AsStackEnumerable()
            ).AddTo(names);
}
