using System.Text.Json.Serialization;

namespace Kassyi.Curius.Tools.Probe;

/// <summary>The line of one kernel in the result table.</summary>
/// <param name="Kernel">The name of the kernel.</param>
/// <param name="Diag">The diagnostics that the analyzers and the compiler report, or <c>-</c>.</param>
/// <param name="Build"><c>ok</c>, the error of the build without analyzers, or <c>-</c> after a diagnostic.</param>
/// <param name="Managed">The result of the managed path.</param>
/// <param name="Native">The result of the native path.</param>
/// <param name="Expected">The result of the kernel run as C#, or <see langword="null"/> without one.</param>
/// <param name="Oracle">The result of the kernel run as plain C# by threads, or why it has none.</param>
/// <param name="Detail">What the columns do not say, such as the text of a build error.</param>
internal sealed record ProbeRow(
    string Kernel,
    string Diag,
    string Build,
    string Managed,
    string Native,
    string Detail = "",
    string? Expected = null,
    string? Oracle = null)
{
    /// <summary>The result of a kernel that did not run although nothing reported it.</summary>
    public const string NotRun = "not run";

    /// <summary>A column that does not apply.</summary>
    public const string None = "-";

    /// <summary>Whether the native path ran, even when it ended the process.</summary>
    [JsonIgnore]
    public bool HasNativeRun => Native is not (NotRun or None);

    /// <summary>
    /// Whether both paths gave a result, or a diagnostic of Curius is the result. Only a row that says so is complete:
    /// a crash, a hang, a build error and an error of the C# compiler are not.
    /// </summary>
    public bool IsComplete { get; init; }
}
