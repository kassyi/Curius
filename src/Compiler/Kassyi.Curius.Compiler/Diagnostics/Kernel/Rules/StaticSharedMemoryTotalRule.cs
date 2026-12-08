namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports a kernel whose static shared memory (its own <c>SharedMemory&lt;T&gt;</c> declarations with a constant count,
/// those of the device functions it reaches, and what Curius itself uses) is more than the 48 KB that a block has on every
/// GPU (CURI0129). The CUDA build of such a kernel fails in ptxas, and the CPU paths build and run it.
/// </summary>
/// <remarks>
/// <see cref="SharedMemorySizeRule"/> warns about each declaration over 32 KB on its own; this rule counts the kernel as a
/// whole. The count is a lower bound (<see cref="StaticSharedMemoryAnalysis"/>), so a kernel that is reported fails in
/// ptxas as well. A dialect that does not build CUDA is checked too: a kernel builds for every dialect.
/// </remarks>
internal sealed class StaticSharedMemoryTotalRule : ISyntaxValidationRule<MethodDeclarationSyntax>
{
    public static readonly StaticSharedMemoryTotalRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
        CuriusDiagnostics.StaticSharedMemoryAboveLimit);

    private StaticSharedMemoryTotalRule()
    {
    }

    public void Analyze(MethodDeclarationSyntax node, ref ValidationContext context)
    {
        var kernel = context.MethodSymbol;
        // The declaration with the body reports; the defining part of a partial method has none
        if (!kernel.HasAttribute(KnownAttributes.GpuKernel) || (node.Body is null && node.ExpressionBody is null))
        {
            return;
        }

        var total = StaticSharedMemoryAnalysis.GetKernelBytes(kernel, context.SemanticModel.Compilation);
        if (total.Total <= StaticSharedMemoryAnalysis.MaxStaticBytes)
        {
            return;
        }

        context.ReportDiagnostic(
            CuriusDiagnostics.StaticSharedMemoryAboveLimit,
            node.Identifier.GetLocation(),
            KernelHostNames.GetMessageName(kernel),
            total.Total,
            total.Own,
            total.Callees,
            total.Internal,
            StaticSharedMemoryAnalysis.MaxStaticBytes);
    }
}
