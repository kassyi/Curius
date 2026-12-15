namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

internal sealed class ParamsModifierNotSupportedRule : ISyntaxValidationRule<ParameterSyntax>
{
    public static readonly ParamsModifierNotSupportedRule Instance = new();
    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(CuriusDiagnostics.ParamsModifierNotSupported);

    private ParamsModifierNotSupportedRule()
    {
    }

    public void Analyze(ParameterSyntax node, ref ValidationContext context)
    {
        if (node.Modifiers.Any(SyntaxKind.ParamsKeyword))
        {
            context.ReportDiagnostic(
                CuriusDiagnostics.ParamsModifierNotSupported,
                node,
                node.Identifier.Text,
                context.MethodSymbol.Name);
        }
    }
}
