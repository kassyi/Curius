namespace Kassyi.Curius.Compiler.Diagnostics.Host;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class HostLoopAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(CuriusDiagnostics.AutoAllocateReturnInLoopWarning);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        IdentifierNameSyntax? identifier = null;

        if (invocation.Expression is IdentifierNameSyntax id)
        {
            identifier = id;
        }
        else if (invocation.Expression is MemberAccessExpressionSyntax memberAccess)
        {
            identifier = memberAccess.Name as IdentifierNameSyntax;
        }

        // The name is only the cheap filter in front of the symbol: a user method of that name is decided by its symbol
        if (identifier == null ||
            !identifier.Identifier.Text.StartsWith(KernelHostNames.LaunchPrefix, StringComparison.Ordinal))
        {
            return;
        }

        if (context.SemanticModel.GetSymbol(invocation) is not IMethodSymbol methodSymbol ||
            !GeneratedLaunchers.IsLauncher(methodSymbol))
        {
            return;
        }

        if (RunsOnEveryTurnOfLoop(invocation))
        {
            context.ReportDiagnostic(CuriusDiagnostics.AutoAllocateReturnInLoopWarning, invocation, identifier.Identifier.Text);
        }
    }

    // Whether the call runs once for each turn of an enclosing loop of its method, not once before the loop starts
    private static bool RunsOnEveryTurnOfLoop(InvocationExpressionSyntax invocation)
    {
        SyntaxNode child = invocation;
        for (var parent = invocation.Parent; parent != null; child = parent, parent = parent.Parent)
        {
            switch (parent)
            {
                // The initializer of a for statement and the collection of a foreach statement run once
                case ForStatementSyntax loop when
                    loop.Declaration != child && !(child is ExpressionSyntax initializer && loop.Initializers.Contains(initializer)):
                case CommonForEachStatementSyntax foreachLoop when foreachLoop.Expression != child:
                case WhileStatementSyntax:
                case DoStatementSyntax:
                    return true;
                // A lambda, a local function or a member runs when it is called, not when the loop that holds it turns
                case AnonymousFunctionExpressionSyntax:
                case LocalFunctionStatementSyntax:
                case AccessorDeclarationSyntax:
                case MemberDeclarationSyntax:
                    return false;
            }
        }

        return false;
    }
}
