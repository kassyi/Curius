namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports a call in GPU code that C# replaces by an interceptor (CURI0133). The rule sees every written call, also one
/// that the transpiler expands without visiting it (a macro statement, a stage of a <c>StackLinq</c> chain). A call that
/// C# removes never runs, and neither does its interceptor (<see cref="RemovedCalls"/>).
/// </summary>
internal sealed class InterceptedCallRule : ISyntaxValidationRule<InvocationExpressionSyntax>
{
    public static readonly InterceptedCallRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(CuriusDiagnostics.InterceptedCallInGpuCode);

    private InterceptedCallRule()
    {
    }

    public void Analyze(InvocationExpressionSyntax invocation, ref ValidationContext context)
    {
        if (context.SemanticModel.GetSymbol(invocation) is IMethodSymbol symbol &&
            InterceptedCalls.TryGetInterceptor(context.SemanticModel, invocation, out var interceptor) &&
            !RemovedCalls.IsInRemovedCall(invocation, context.SemanticModel))
        {
            context.ReportDiagnostic(CuriusDiagnostics.InterceptedCallInGpuCode, invocation,
                symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat),
                interceptor.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat));
        }
    }
}
