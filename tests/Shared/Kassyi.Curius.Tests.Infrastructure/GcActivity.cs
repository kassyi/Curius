#nullable enable
using System.Globalization;
using System.Runtime;

namespace Kassyi.Curius.Tests.Infrastructure;

/// <summary>
/// How a test host collected its garbage: the settings that decide it and what was allocated between two collections.
/// </summary>
/// <remarks>
/// The GC chooses its gen 0 budget from the processor's cache and does not report it. The memory allocated per
/// collection follows that budget, so this value tells machines with a small and a large budget apart. It is not the
/// budget itself: large objects count as allocated too, and a forced collection counts as one.
/// </remarks>
/// <param name="AllocatedBytes">The bytes the process allocated on the managed heap.</param>
/// <param name="Collections">The number of collections of any generation.</param>
/// <param name="Gen0MaxBudget">The <c>System.GC.Gen0MaxBudget</c> setting, or <see langword="null"/> when unset.</param>
/// <param name="ConserveMemory">The <c>System.GC.ConserveMemory</c> setting, or <see langword="null"/> when unset.</param>
/// <param name="IsServer">Whether the server GC runs.</param>
/// <param name="Processors">The number of processors the process may use.</param>
public sealed record GcActivity(
    long AllocatedBytes,
    int Collections,
    string? Gen0MaxBudget,
    string? ConserveMemory,
    bool IsServer,
    int Processors)
{
    private const double BytesPerMegabyte = 1024 * 1024;

    /// <summary>
    /// Reads the values of the current process.
    /// </summary>
    /// <returns>The values since the process started.</returns>
    public static GcActivity ReadCurrent() => new(
        GC.GetTotalAllocatedBytes(),
        GC.CollectionCount(0),
        AppContext.GetData("System.GC.Gen0MaxBudget")?.ToString(),
        AppContext.GetData("System.GC.ConserveMemory")?.ToString(),
        GCSettings.IsServerGC,
        Environment.ProcessorCount
    );

    /// <summary>
    /// Formats the values as one line of the memory report, which CI prints.
    /// </summary>
    /// <returns>The line, without a line break.</returns>
    public string ToReportLine()
    {
        string perCollection = Collections == 0
            ? "no collection"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{AllocatedBytes / BytesPerMegabyte / Collections:F1} MB allocated per collection");
        return string.Create(
            CultureInfo.InvariantCulture,
            $"GC: {perCollection}\t{Collections} collections\tGen0MaxBudget {Gen0MaxBudget ?? "unset"}\t"
            + $"ConserveMemory {ConserveMemory ?? "unset"}\t{(IsServer ? "server" : "workstation")}\t"
            + $"{Processors} processors");
    }
}
