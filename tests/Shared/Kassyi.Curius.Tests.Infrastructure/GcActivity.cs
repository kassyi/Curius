#nullable enable
using System.Globalization;
using System.Runtime;

namespace Kassyi.Curius.Tests.Infrastructure;

/// <summary>
/// How a test host collected its garbage: the settings that decide it and what was allocated between two collections.
/// </summary>
/// <remarks>
/// The GC chooses its gen 0 budget from the processor's cache. The memory allocated per collection follows that budget,
/// so this value tells machines with a small and a large budget apart. It is not the budget itself: large objects count
/// as allocated too, and a forced collection counts as one.
/// </remarks>
/// <param name="AllocatedBytes">The bytes the process allocated on the managed heap.</param>
/// <param name="Collections">The number of collections of any generation.</param>
/// <param name="Gen0MaxBudget">
/// The largest gen 0 budget in bytes that the GC uses: the setting of the project or the environment, else the GC's own
/// choice. <see langword="null"/> when the runtime does not report it.
/// </param>
/// <param name="ConserveMemory">
/// The level of memory conservation in effect, <c>0</c> for none. <see langword="null"/> when the runtime does not
/// report it.
/// </param>
/// <param name="IsServer">Whether the server GC runs.</param>
/// <param name="Processors">The number of processors the process may use.</param>
public sealed record GcActivity(
    long AllocatedBytes,
    int Collections,
    long? Gen0MaxBudget,
    long? ConserveMemory,
    bool IsServer,
    int Processors)
{
    private const double BytesPerMegabyte = 1024 * 1024;

    /// <summary>
    /// Reads the values of the current process.
    /// </summary>
    /// <returns>The values since the process started.</returns>
    public static GcActivity ReadCurrent()
    {
        // The values in effect: a setting of the environment wins over the one of the project
        IReadOnlyDictionary<string, object> settings = GC.GetConfigurationVariables();
        return new GcActivity(
            GC.GetTotalAllocatedBytes(),
            GC.CollectionCount(0),
            settings.GetValueOrDefault("GCGen0MaxBudget") as long?,
            settings.GetValueOrDefault("GCConserveMem") as long?,
            GCSettings.IsServerGC,
            Environment.ProcessorCount
        );
    }

    /// <summary>
    /// Appends the values as one line to <c>&lt;assembly&gt;.gc.tsv</c>.
    /// </summary>
    /// <param name="directory">The directory of the memory report.</param>
    /// <param name="assemblyName">The name of the test assembly.</param>
    public void AppendTo(string directory, string assemblyName) =>
        File.AppendAllText(
            Path.Combine(directory, assemblyName + ".gc.tsv"),
            ToReportLine(assemblyName) + Environment.NewLine
        );

    /// <summary>
    /// Formats the values as one line of the memory report, which CI prints.
    /// </summary>
    /// <param name="assemblyName">The name of the test assembly.</param>
    /// <returns>The line, without a line break.</returns>
    public string ToReportLine(string assemblyName)
    {
        string perCollection = Collections == 0
            ? "no collection"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{AllocatedBytes / BytesPerMegabyte / Collections:F1} MB allocated per collection");
        return string.Create(
            CultureInfo.InvariantCulture,
            $"GC of {assemblyName}: {perCollection}\t{Collections} collections\t"
            + $"Gen0MaxBudget {Gen0MaxBudget?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}\t"
            + $"ConserveMemory {ConserveMemory?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}\t"
            + $"{(IsServer ? "server" : "workstation")}\t{Processors} processors");
    }
}
