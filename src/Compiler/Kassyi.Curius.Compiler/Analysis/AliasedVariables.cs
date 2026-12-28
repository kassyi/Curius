namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The locals and parameters of a member that have another name besides their own: their address is taken
/// (<c>&amp;x</c>, also by a fixed-size buffer that becomes a pointer), a <c>ref</c> expression names them
/// (<c>ref int r = ref x;</c>, <c>return ref x;</c>), a call takes them by reference and may hand the reference back,
/// or a lambda or local function captures them (the lambda of a Gpu macro such as <c>Gpu.ForUnroll</c> is expanded in
/// place and captures nothing). A write through the other name changes them, so <see cref="ExpressionEffects"/> treats
/// them as memory.
/// </summary>
/// <remarks>
/// <para>
/// Computed once per member declaration (the outermost one, which holds its lambdas and local functions) and cached for
/// the life of its syntax node.
/// </para>
/// <para>
/// [WHY] The cache holds the spans of the declarations, not their symbols: Roslyn reuses the syntax tree of an
/// unchanged file in the next compilation, where the symbols are new objects, so a cache of symbols would answer false
/// for every later compilation (and keep the old one alive). A span is the same in every compilation that shares the
/// tree.
/// </para>
/// </remarks>
internal static class AliasedVariables
{
    private static readonly ConditionalWeakTable<SyntaxNode, HashSet<TextSpan>> s_aliased = new();

    /// <summary>
    /// Whether <paramref name="variable"/>, a local or parameter declared in source, has another name.
    /// </summary>
    public static bool Contains(ISymbol variable, Compilation compilation)
    {
        if (GetDeclaration(variable) is not { } reference ||
            !compilation.ContainsSyntaxTree(reference.SyntaxTree))
        {
            return false;
        }

        // A parameter that a type declares, not a member: a member reads a parameter of the primary constructor from a
        // field of its struct, which this and the other members reach as well
        return GetOutermostMember(reference.GetSyntax()) is not { } member ||
               s_aliased.GetValue(member, m => Collect(m, compilation)).Contains(reference.Span);
    }

    // The outermost member that holds node. A top-level statement (GlobalStatementSyntax) counts as its own member;
    // device code never consists of top-level statements, so they are not followed further.
    internal static SyntaxNode? GetOutermostMember(SyntaxNode node)
    {
        SyntaxNode? member = null;
        for (var current = node; current != null; current = current.Parent)
        {
            if (current is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax
                and not BaseNamespaceDeclarationSyntax)
            {
                member = current;
            }
        }

        return member;
    }

    private static HashSet<TextSpan> Collect(SyntaxNode member, Compilation compilation)
    {
        var model = compilation.GetCachedSemanticModel(member.SyntaxTree);
        var aliased = new HashSet<TextSpan>();
        foreach (var node in member.DescendantNodesAndSelf())
        {
            switch (node)
            {
                case PrefixUnaryExpressionSyntax addressOf when addressOf.IsKind(SyntaxKind.AddressOfExpression):
                    AddRoot(addressOf.Operand, model, aliased);
                    break;
                case MemberAccessExpressionSyntax buffer when IsBufferAddress(buffer, model):
                    AddRoot(buffer, model, aliased);
                    break;
                case RefExpressionSyntax reference:
                    AddRoot(reference.Expression, model, aliased);
                    break;
                // foreach (ref int e in buffer): e is an element of buffer
                case ForEachStatementSyntax { Type: RefTypeSyntax } loop:
                    AddRoot(loop.Expression, model, aliased);
                    break;
                case InvocationExpressionSyntax invocation:
                    AddCall(invocation, model, aliased);
                    break;
                case AnonymousFunctionExpressionSyntax lambda when !IsMacroBody(lambda, model):
                    AddCaptured(lambda, model, aliased);
                    break;
                case LocalFunctionStatementSyntax localFunction:
                    AddCaptured(localFunction, model, aliased);
                    break;
            }
        }

        return aliased;
    }

    // The variables that a call may give another name: its receiver (u.GetRef(), v.Self() of a this ref parameter) and
    // the arguments that it takes by reference
    private static void AddCall(
        InvocationExpressionSyntax invocation,
        SemanticModel model,
        HashSet<TextSpan> aliased
    )
    {
        var method = model.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
        AddReferenceArguments(method, invocation.ArgumentList.Arguments, model, aliased);
        if (method is { IsStatic: false } or { MethodKind: MethodKind.ReducedExtension } &&
            invocation.Expression is MemberAccessExpressionSyntax access &&
            model.GetTypeInfo(access.Expression).Type is { IsValueType: true } &&
            MayReturnReceiver(method) &&
            IsVariable(access.Expression, model))
        {
            AddRoot(access.Expression, model, aliased);
        }
    }

    // A call that returns a reference may return one of its arguments: Choose(ref x, ref y), Pick(x) of an in parameter
    // (Pick(x + 1), and Pick(x) of an in long parameter and an int x, pass a temporary, not x). A call without a symbol
    // (a function pointer) counts as one that does
    private static void AddReferenceArguments(
        IMethodSymbol? method,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        SemanticModel model,
        HashSet<TextSpan> aliased
    )
    {
        if (method != null && !MayReturnReference(method))
        {
            return;
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            var expression = arguments[i].Expression;
            if (arguments[i].RefKindKeyword.IsKind(SyntaxKind.RefKeyword, SyntaxKind.InKeyword) ||
                (method?.FindParameter(arguments, i)?.RefKind is RefKind.In or RefKind.RefReadOnlyParameter &&
                 model.GetConversion(expression).IsIdentity &&
                 IsVariable(expression, model)))
            {
                AddRoot(expression, model, aliased);
            }
        }
    }

    // A form without an operation counts as a variable
    private static bool IsVariable(ExpressionSyntax expression, SemanticModel model) =>
        model.GetSafeOperation(expression.UnwrapValueWrappers()) is not { } operation || operation.IsVariable();

    // By its result or by an out parameter. A ref struct cannot carry the reference: device code has neither ref fields
    // (#2500) nor a span of a variable (#2502)
    private static bool MayReturnReference(IMethodSymbol method) =>
        method.RefKind != RefKind.None ||
        method.ReturnType is IPointerTypeSymbol ||
        method.Parameters
            .AsStackEnumerable()
            .Any(static parameter => parameter is { RefKind: RefKind.Out, Type: IPointerTypeSymbol });

    // An extension method returns its this parameter as any other one, when it takes it by reference
    private static bool MayReturnReceiver(IMethodSymbol method) =>
        MayReturnReference(method) &&
        (method.ReducedFrom?.Parameters[0] ?? GetExtensionReceiver(method)) is not { RefKind: RefKind.None };

    private static IParameterSymbol? GetExtensionReceiver(IMethodSymbol method) =>
        method.ContainingType is { IsExtension: true } extension ? extension.ExtensionParameter : null;

    // A fixed-size buffer is the address of its first element (int* p = s.Buffer, Set(s.Buffer)), except where it is
    // indexed (s.Buffer[i])
    private static bool IsBufferAddress(MemberAccessExpressionSyntax access, SemanticModel model) =>
        access.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
        access.Parent is not ElementAccessExpressionSyntax &&
        model.GetSymbolInfo(access).Symbol is IFieldSymbol { IsFixedSizeBuffer: true };

    // The lambda of a Gpu macro (Gpu.ForUnroll, Gpu.GridStrideLoop ...), whose body the transpiler expands in place: it
    // is not a closure, so what it names is not captured
    private static bool IsMacroBody(AnonymousFunctionExpressionSyntax lambda, SemanticModel model) =>
        lambda.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax invocation } &&
        model.GetSymbolInfo(invocation).Symbol is IMethodSymbol macro &&
        GpuMacroClassifier.Classify(macro).HasBody;

    // The locals and parameters declared outside function that its body names
    private static void AddCaptured(SyntaxNode function, SemanticModel model, HashSet<TextSpan> aliased) =>
        function.DescendantNodes()
            .AsStackEnumerable()
            .OfType<IdentifierNameSyntax>()
            .Select((Model: model, Function: function), static (identifier, s) =>
                s.Model.GetSymbolInfo(identifier).Symbol is { } symbol &&
                symbol is ILocalSymbol or IParameterSymbol &&
                !IsDeclaredIn(symbol, s.Function)
                    ? symbol
                    : null
            ).OfType<ISymbol>()
            .Do(aliased, static (symbol, set) => AddDeclaration(symbol, set));

    private static void AddDeclaration(ISymbol variable, HashSet<TextSpan> aliased)
    {
        if (GetDeclaration(variable) is { } declaration)
        {
            aliased.Add(declaration.Span);
        }
    }

    // The declaration of variable, or for the value parameter of a setter, which has none, its accessor
    private static SyntaxReference? GetDeclaration(ISymbol variable) =>
        variable.DeclaringSyntaxReferences is [var declaration, ..]
            ? declaration
            : variable is IParameterSymbol { ContainingSymbol.DeclaringSyntaxReferences: [var accessor, ..] }
                ? accessor
                : null;

    private static bool IsDeclaredIn(ISymbol symbol, SyntaxNode function) =>
        symbol.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .Any(function, static (reference, f) =>
                reference.SyntaxTree == f.SyntaxTree && f.Span.Contains(reference.Span)
            );

    // The local or parameter that a location starts at: x, x.Field, x.Inline[i] (a struct holds its fields), each also
    // in parentheses, checked or unchecked, or with !
    private static void AddRoot(ExpressionSyntax expression, SemanticModel model, HashSet<TextSpan> aliased)
    {
        while (true)
        {
            expression = expression.UnwrapValueWrappers();
            switch (expression)
            {
                case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                                                              model.GetTypeInfo(access.Expression).Type is
                                                                  { IsValueType: true }:
                    expression = access.Expression;
                    continue;
                case ElementAccessExpressionSyntax element when model.GetTypeInfo(element.Expression).Type is
                    { IsValueType: true }:
                    expression = element.Expression;
                    continue;
                case IdentifierNameSyntax identifier:
                    AddVariable(identifier, model, aliased);
                    return;
                // Memory: a member or an element of a class, an array or a pointer, *p, this
                case MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or ThisExpressionSyntax:
                case PrefixUnaryExpressionSyntax indirection
                    when indirection.IsKind(SyntaxKind.PointerIndirectionExpression):
                // Collect reads the ref branches of a ref conditional and the variables that a call takes by reference
                // (Choose(ref x, ref y)) by themselves
                case ConditionalExpressionSyntax or RefExpressionSyntax or InvocationExpressionSyntax:
                    return;
                // A form not listed: every variable it names may be the location
                default:
                    foreach (var node in expression.DescendantNodesAndSelf())
                    {
                        if (node is IdentifierNameSyntax named)
                        {
                            AddVariable(named, model, aliased);
                        }
                    }

                    return;
            }
        }
    }

    private static void AddVariable(IdentifierNameSyntax name, SemanticModel model, HashSet<TextSpan> aliased)
    {
        if (model.GetSymbolInfo(name).Symbol is { } variable &&
            variable is ILocalSymbol or IParameterSymbol { RefKind: RefKind.None })
        {
            AddDeclaration(variable, aliased);
        }
    }
}
