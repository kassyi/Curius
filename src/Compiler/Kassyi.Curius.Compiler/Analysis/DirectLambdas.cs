using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The lambdas that the code around them calls directly: every call of a direct lambda is a call that is written there, with
/// that lambda as its only possible target, and each callable that holds such a call is only called itself. No lambda in its
/// body that can read the mask outlives the call. Such a lambda can take a hidden parameter, as a local function does.
/// </summary>
/// <remarks>
/// The tables are closed: a form that they do not list makes the lambda not direct, so a lambda is never half direct (a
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
/// <list type="table">
/// <listheader><term>A callable that holds a call of <c>f</c>, inside the scope of <c>f</c></term><description>Direct</description></listheader>
/// <item><term>A local function, or a lambda that a local holds</term><description>when it is only called, and so is each
/// callable that holds a call of it</description></item>
/// <item><term>The body of a macro (<c>Gpu.ForUnroll</c> and the like)</term><description>yes, it is written in
/// place</description></item>
/// <item><term>A local function that is converted to a delegate, a returned lambda, an argument, anything
/// else</term><description>no</description></item>
/// </list>
/// <list type="table">
/// <listheader><term>A lambda in the body of <c>f</c>, at any depth</term><description>Direct</description></listheader>
/// <item><term>A direct lambda, or the body of a macro</term><description>yes</description></item>
/// <item><term>One that cannot reach <c>Warp.ActiveMask()</c></term><description>yes</description></item>
/// <item><term>Any other: an argument (of a LINQ query too), a returned value, a copied one</term><description>no</description></item>
/// </list>
/// [WHY] The hidden parameter is read only while the call that received it runs. A callable that calls <c>f</c> takes the
/// parameter as well, to pass it on: one that also runs through a delegate would be called without the argument. A lambda in
/// the body of <c>f</c> without a parameter of its own reads that of <c>f</c>: a closure that outlives the call would read a
/// parameter that has ended.
/// <para>
/// <see cref="DelegateSingleTarget"/> asks less: that nothing writes the local again. The lambda that it gives may also run
/// through a copy of the delegate, so its calls are not all known.
/// </para>
/// </remarks>
internal static class DirectLambdas
{
    private static readonly PerCompilationSymbolCache<ILocalSymbol, AnonymousFunctionExpressionSyntax?> s_lambdas = new();

    // The calls of a local or local function; null when one of its uses is not a call of it.
    // [WHY] The callers of a lambda are followed for each lambda, and each look for the uses walks the whole scope: in a chain
    // of n lambdas that would be n * n / 2 walks
    private static readonly PerCompilationSymbolCache<ISymbol, List<SimpleNameSyntax>?> s_calls = new();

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

    // The lambda that the local holds from its declaration on, when it is direct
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
        var calls = new List<SimpleNameSyntax>();
        return GetHeld(local, compilation) is { } held &&
               compilation.GetCachedSemanticModel(held.Lambda.SyntaxTree) is var model &&
               TryAddCalls(local, held.Scope, model, calls) &&
               AreCallersOnlyCalled(calls, held.Scope, model) &&
               !HoldsEscapingRead(held.Lambda, model)
            ? held.Lambda
            : null;
    }

    // The lambda that the local is declared with, and the node that holds every use of the local
    private static (AnonymousFunctionExpressionSyntax Lambda, SyntaxNode Scope)? GetHeld(ILocalSymbol local,
        Compilation compilation) =>
        local is { IsRef: false, Type.TypeKind: TypeKind.Delegate } &&
        local.DeclaringSyntaxReferences is [var reference] &&
        reference.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } value } declarator &&
        compilation.ContainsSyntaxTree(declarator.SyntaxTree) &&
        GetLambda(value, local.Type, compilation.GetCachedSemanticModel(declarator.SyntaxTree)) is { } lambda &&
        GetScope(declarator.Parent?.Parent) is { } scope
            ? (lambda, scope)
            : null;

    // Whether each callable that holds one of the calls is only called itself, up to the scope of the lambda. The list grows
    // by the calls of those callables, whose own callers must be only called as well
    private static bool AreCallersOnlyCalled(List<SimpleNameSyntax> calls, SyntaxNode scope, SemanticModel model)
    {
        var callers = new HashSet<SyntaxNode>();
        for (var i = 0; i < calls.Count; i++)
        {
            for (var node = calls[i].Parent; node is not null && node != scope; node = node.Parent)
            {
                // The body of a macro (Gpu.ForUnroll and the like) is written in place: it is no callable of its own
                if (ActiveMaskIterationPlanner.IsNestedCallable(node) &&
                    !GpuMacroClassifier.ClassifyBody(node, model).HasBody &&
                    callers.Add(node) &&
                    !TryAddCallsOf(node, model, calls))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// The lambda that the local of <paramref name="call"/>, <c>f(...)</c> or <c>f.Invoke(...)</c>, is declared with, whatever
    /// else the local is used for.
    /// </summary>
    public static bool TryGetCalledHeld(InvocationExpressionSyntax call, SemanticModel semanticModel,
        [NotNullWhen(true)] out AnonymousFunctionExpressionSyntax? lambda)
    {
        lambda = semanticModel.GetSafeOperation(call) is IInvocationOperation operation &&
                 GetCalledLocal(operation) is { } local &&
                 GetHeld(local, semanticModel.Compilation) is { } held
            ? held.Lambda
            : null;
        return lambda is not null;
    }

    // Whether a lambda in the body of the lambda, other than a direct one, may read the mask. It has no hidden parameter of
    // its own, so it would read that of the lambda around it, and nothing says that it runs only during the call
    private static bool HoldsEscapingRead(AnonymousFunctionExpressionSyntax lambda, SemanticModel model) =>
        lambda.Body
            .DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Any(model, static (node, semanticModel) =>
                node is AnonymousFunctionExpressionSyntax inner &&
                !GpuMacroClassifier.ClassifyBody(inner, semanticModel).HasBody &&
                !IsHeldAndDirect(inner, semanticModel) &&
                SuspensionAnalysis.LambdaMayReachActiveMask(inner, semanticModel.Compilation)
            );

    private static bool IsHeldAndDirect(AnonymousFunctionExpressionSyntax lambda, SemanticModel model) =>
        GetDeclarator(lambda) is { } declarator &&
        model.GetDeclaredSymbol(declarator) is ILocalSymbol local &&
        TryGetHeld(local, model.Compilation, out var held) &&
        held == lambda;

    // Adds the calls of a local function or of a lambda that a local holds; false when it can run in another way
    private static bool TryAddCallsOf(SyntaxNode callable, SemanticModel model, List<SimpleNameSyntax> calls) =>
        callable is LocalFunctionStatementSyntax function
            ? model.GetDeclaredSymbol(function) is { } symbol &&
              GetScope(function) is { } functionScope &&
              TryAddCalls(symbol, functionScope, model, calls)
            : GetDeclarator(callable) is { } declarator &&
              model.GetDeclaredSymbol(declarator) is ILocalSymbol local &&
              GetHeld(local, model.Compilation) is { } held &&
              held.Lambda == callable &&
              TryAddCalls(local, held.Scope, model, calls);

    // Adds the uses of the local or local function in its scope; false when one of them is not a call of it
    private static bool TryAddCalls(ISymbol callable, SyntaxNode scope, SemanticModel model, List<SimpleNameSyntax> calls)
    {
        var known = s_calls.For(model.Compilation);
        if (!known.TryGetValue(callable, out var found))
        {
            found = FindCalls(callable, scope, model);
            known.TryAdd(callable, found);
        }

        if (found is null)
        {
            return false;
        }

        calls.AddRange(found);
        return true;
    }

    private static List<SimpleNameSyntax>? FindCalls(ISymbol callable, SyntaxNode scope, SemanticModel model)
    {
        var calls = new List<SimpleNameSyntax>();
        foreach (var node in scope.DescendantNodes())
        {
            // A name without one symbol (nameof of a local function) counts as a use
            if (node is not SimpleNameSyntax name ||
                name.Identifier.ValueText != callable.Name ||
                model.GetSymbolInfo(name).Symbol is { } symbol &&
                !SymbolEqualityComparer.Default.Equals(symbol.OriginalDefinition, callable))
            {
                continue;
            }

            if (!IsCall(name, callable, model))
            {
                return null;
            }

            calls.Add(name);
        }

        return calls;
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

    // The node that holds every use of what the statement declares: the list of statements around it, which is the whole
    // switch for a section of it, or the statement itself when it declares a local in its head (for, using, fixed)
    private static SyntaxNode? GetScope(SyntaxNode? declaration) =>
        declaration switch
        {
            LocalDeclarationStatementSyntax or LocalFunctionStatementSyntax => declaration.Parent switch
            {
                SwitchSectionSyntax { Parent: { } switchStatement } => switchStatement,
                LabeledStatementSyntax label => GetScopeOfLabeled(label),
                var parent => parent
            },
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

    private static bool IsCall(SimpleNameSyntax name, ISymbol callable, SemanticModel model) =>
        callable is ILocalSymbol
            ? model.GetOperation(name) is ILocalReferenceOperation { Parent: IInvocationOperation call } use &&
              call.Instance == use &&
              GetCalledLocal(call) is not null
            : name.Parent is InvocationExpressionSyntax invocation && invocation.Expression == name;

    // f of f(...) and f.Invoke(...), which are one operation
    private static ILocalSymbol? GetCalledLocal(IInvocationOperation call) =>
        DelegateInvocation.IsDelegateInvoke(call.TargetMethod) && call.Instance is ILocalReferenceOperation { Local: var local }
            ? local
            : null;
}
