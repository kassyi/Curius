namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

internal interface IValidationRule
{
    ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
    {
        get;
    }
}

