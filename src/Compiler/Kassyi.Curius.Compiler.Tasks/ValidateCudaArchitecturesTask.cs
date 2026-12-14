namespace Kassyi.Curius.Compiler.Tasks;

/// <summary>
/// MSBuild task that checks the <c>CuriusTargetArchitectures</c> entries without running nvcc, so that a malformed
/// entry fails the build also where the CUDA compilation is skipped. It logs nothing when every entry is valid.
/// </summary>
public class ValidateCudaArchitecturesTask : Microsoft.Build.Utilities.Task
{
    /// <summary>Gets or sets the value of <c>CuriusTargetArchitectures</c> (entries separated by <c>;</c>).</summary>
    public string TargetArchitectures { get; set; } = "";

    /// <inheritdoc />
    public override bool Execute() =>
        NvccArchitectures.ReportInvalidEntries(Log, NvccArchitectures.Parse(TargetArchitectures));
}
