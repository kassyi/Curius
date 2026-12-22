using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The lambdas that the code around them calls directly: every call of a direct lambda is a call that is written there, with
/// that lambda as its only possible target. Such a lambda can take a hidden parameter, as a local function does.
/// </summary>
/// <remarks>
/// Both tables are closed: a form that they do not list makes the lambda not direct, so a lambda is never half direct (a
/// call that misses the hidden argument). A lambda that is not direct is emitted without a hidden parameter.
/// <list type="table">
/// <listheader><term>Where the lambda or anonymous method is written</term><description>Direct</description></listheader>
/// <item><term>The initializer of a local of a delegate type that is not a <c>ref</c> local, also in parentheses or in a
/// cast to the type of the local</term><description>when every use of the local is</description></item>
/// <item><term>An argument, the right side of an assignment, a returned value, an operand of <c>?:</c>, <c>??</c>,
/// <c>+</c>, <c>-</c> or a switch expression, an element of a tuple, a collection or an initializer, the operand of
/// <c>new D(...)</c>, a lambda invoked in place, anything else</term><description>no</description></item>
/// </list>
/// <list type="table">
/// <listheader><term>A use of the local <c>f</c>, in nested lambdas and local functions too</term><description>Direct</description></listheader>
/// <item><term><c>f(...)</c>, <c>f.Invoke(...)</c></term><description>yes</description></item>
/// <item><term><c>f?.Invoke(...)</c>, an argument, a target or value of an assignment, <c>ref</c> / <c>out</c> /
/// <c>in</c>, <c>+=</c>, a comparison, <c>nameof(f)</c>, a returned value, another member of the delegate, anything
/// else</term><description>no</description></item>
/// </list>
/// <see cref="DelegateSingleTarget"/> asks less: that nothing writes the local again. The lambda that it gives may also run
/// through a copy of the delegate, so its calls are not all known.
/// </remarks>
internal static class DirectLambdas
{
    private static readonly PerCompilationSymbolCache<ILocalSymbol, AnonymousFunctionExpressionSyntax?> s_lambdas = new();

    /// <summary>
    /// The direct lambda that <paramref name="call"/> runs, a node of the compilation: the call is <c>f(...)</c> or
    /// <c>f.Invoke(...)</c> of a local <c>f</c> that holds one. <paramref name="call"/> may be a copy that lowering made.
    /// </summary>
    public static bool TryGetCalled(InvocationExpressionSyntax call, SemanticModel semanticModel,
        [NotNullWhen(true)] out AnonymousFunctionExpressionSyntax? lambda)
    {
        if (semanticModel.GetSafeOperation(call) is IInvocationOperation operation &&
            GetCalledLocal(operation) is { } local)
        {
            return TryGetHeld(local, semanticModel.Compilation, out lambda);
        }

        lambda = null;
        return false;
    }

    /// <summary>
    /// The node of the compilation that <paramref name="lambda"/>, which may be a copy that lowering made, stands for, when
    /// it is a direct lambda.
    /// </summary>
    public static bool TryGetDirect(AnonymousFunctionExpressionSyntax lambda, SemanticModel semanticModel,
        [NotNullWhen(true)] out AnonymousFunctionExpressionSyntax? original)
    {
        original = null;
        return semanticModel.TryGetOriginalNode(lambda, out var node, out var originalModel) &&
               GetDeclarator(node) is { } declarator &&
               originalModel.GetDeclaredSymbol(declarator) is ILocalSymbol local &&
               TryGetHeld(local, originalModel.Compilation, out original) &&
               original == node;
    }

    // The lambda that the local holds from its declaration on, when every use of the local is a call of it
    private static bool TryGetHeld(ILocalSymbol local, Compilation compilation,
        [NotNullWhen(true)] out AnonymousFunctionExpressionSyntax? lambda)
    {
        var lambdas = s_lambdas.For(compilation);
        if (!lambdas.TryGetValue(local, out lambda))
        {
            lambda = Find(local, compilation);
            lambdas.TryAdd(local, lambda);
        }

        return lambda is not null;
    }

    private static AnonymousFunctionExpressionSyntax? Find(ILocalSymbol local, Compilation compilation)
    {
        if (local is not { IsRef: false, Type.TypeKind: TypeKind.Delegate } ||
            local.DeclaringSyntaxReferences is not [var reference] ||
            reference.GetSyntax() is not VariableDeclaratorSyntax { Initializer.Value: { } value } declarator ||
            !compilation.ContainsSyntaxTree(declarator.SyntaxTree))
        {
            return null;
        }

        var model = compilation.GetCachedSemanticModel(declarator.SyntaxTree);
        return GetLambda(value, local.Type, model) is { } lambda &&
               GetScope(declarator) is { } scope &&
               !scope.DescendantNodes()
                   .AsStackEnumerable()
                   .OfType<IdentifierNameSyntax>()
                   .Any((model, local), static (identifier, state) => IsUseOtherThanCall(identifier, state.model, state.local))
            ? lambda
            : null;
    }

    // The lambda in the initializer of a local of the type, through parentheses and casts to that type
    private static AnonymousFunctionExpressionSyntax? GetLambda(ExpressionSyntax value, ITypeSymbol type, SemanticModel model)
    {
        while (true)
        {
            switch (value)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    value = parenthesized.Expression;
                    break;
                case CastExpressionSyntax cast when SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(cast).Type, type):
                    value = cast.Expression;
                    break;
                default:
                    return value as AnonymousFunctionExpressionSyntax;
            }
        }
    }

    // The declarator whose initializer holds the lambda, through the forms that GetLambda goes through
    private static VariableDeclaratorSyntax? GetDeclarator(SyntaxNode lambda)
    {
        var node = lambda.Parent;
        while (node is ParenthesizedExpressionSyntax or CastExpressionSyntax)
        {
            node = node.Parent;
        }

        return node is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } ? declarator : null;
    }

    // The node that holds every use of the local: the list of statements that declares it, which is the whole switch for a
    // section of it, or the statement that declares it in its head (for, using, fixed)
    private static SyntaxNode? GetScope(VariableDeclaratorSyntax declarator) =>
        declarator.Parent?.Parent switch
        {
            LocalDeclarationStatementSyntax { Parent: SwitchSectionSyntax { Parent: { } switchStatement } } => switchStatement,
            LocalDeclarationStatementSyntax { Parent: LabeledStatementSyntax label } => GetScopeOfLabeled(label),
            LocalDeclarationStatementSyntax statement => statement.Parent,
            { } head => head,
            null => null
        };

    private static SyntaxNode? GetScopeOfLabeled(LabeledStatementSyntax label)
    {
        SyntaxNode? node = label;
        while (node is LabeledStatementSyntax)
        {
            node = node.Parent;
        }

        return node is SwitchSectionSyntax ? node.Parent : node;
    }

    private static bool IsUseOtherThanCall(IdentifierNameSyntax identifier, SemanticModel model, ILocalSymbol local) =>
        identifier.Identifier.ValueText == local.Name &&
        SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier).Symbol, local) &&
        !(model.GetOperation(identifier) is ILocalReferenceOperation { Parent: IInvocationOperation call } use &&
          call.Instance == use &&
          GetCalledLocal(call) is not null);

    // f of f(...) and f.Invoke(...), which are one operation
    private static ILocalSymbol? GetCalledLocal(IInvocationOperation call) =>
        DelegateInvocation.IsDelegateInvoke(call.TargetMethod) && call.Instance is ILocalReferenceOperation { Local: var local }
            ? local
            : null;
}
