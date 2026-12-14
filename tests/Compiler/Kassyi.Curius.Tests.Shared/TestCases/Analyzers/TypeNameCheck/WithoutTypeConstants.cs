using Microsoft.CodeAnalysis;

namespace UserAnalyzer;

// Not the Curius compiler (no Kassyi.Curius.Compiler.TypeConstants), so the check does not run.
internal static class NameChecks
{
    public static bool IsGpu(ITypeSymbol type) => type.Name == "Gpu";
}
