namespace Kassyi.Curius.Compiler.Models;

/// <summary>
/// The barrier models of the two CPU paths (<c>CuriusNativeBarrierModel</c>, <c>CuriusManagedBarrierModel</c>) and
/// whether the project builds them (<c>CuriusTargetDialect</c> is not CUDA).
/// </summary>
internal readonly record struct CpuBarrierModels(
    NativeBarrierModel Native,
    ManagedBarrierModel Managed,
    bool BuildsCpuPaths)
{
    /// <summary>
    /// The MSBuild property that the targets file computes: whether every native target of the build has CPU stacks.
    /// </summary>
    public const string NativeStacksProperty = "build_property.CuriusNativeStacksAvailable";

    /// <summary>
    /// Whether every native target of the build has CPU stacks. A missing value counts as none: a kernel then stays on
    /// the state machine and its diagnostics appear.
    /// </summary>
    public bool NativeStacksAvailable { get; init; }

    public static CpuBarrierModels Read(AnalyzerConfigOptions globalOptions) => new(
        NativeBarrierModels.Read(globalOptions),
        ManagedBarrierModels.Read(globalOptions),
        !TranspilerDialects.IsCuda(TranspilerDialects.GetName(globalOptions)))
    {
        NativeStacksAvailable = ReadNativeStacksAvailable(globalOptions)
    };

    public static bool ReadNativeStacksAvailable(AnalyzerConfigOptions globalOptions) =>
        globalOptions.TryGetValue(NativeStacksProperty, out var value) &&
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
}
