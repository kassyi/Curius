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
    public static CpuBarrierModels Read(AnalyzerConfigOptions globalOptions) => new(
        NativeBarrierModels.Read(globalOptions),
        ManagedBarrierModels.Read(globalOptions),
        !TranspilerDialects.IsCuda(TranspilerDialects.GetName(globalOptions)));
}
