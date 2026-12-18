using Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.Macros;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports a kernel that is not cooperative but calls a device function that reaches <c>Gpu.SyncGrid</c> (CURI0030),
/// where the call is.
/// </summary>
/// <remarks>
/// A <c>Gpu.SyncGrid</c> written in the body of the kernel is reported by <see cref="GpuMacroArgumentRule"/>; this rule
/// covers the ones the kernel reaches through the device functions it calls (#694).
/// </remarks>
internal sealed class CooperativeReachRule : ISyntaxValidationRule<MethodDeclarationSyntax>
{
    public static readonly CooperativeReachRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
        CuriusDiagnostics.SyncGridRequiresCooperativeKernel);

    private CooperativeReachRule()
    {
    }

    public void Analyze(MethodDeclarationSyntax node, ref ValidationContext context) =>
        SyncGridChecks.CheckReachedFromKernel(node, ref context);
}
