namespace Kassyi.Curius.Compiler.Opening;

/// <summary>
/// The closed list of the deconstructing assignments that <see cref="DeconstructionOpener"/> writes as plain statements,
/// and the switch that turns it on.
/// </summary>
/// <remarks>
/// The default answer is no: a form that is not on the list keeps the translation it has without the switch. It is not
/// refused, because the compiler accepts it. A form that the list takes is always opened; it never falls back halfway.
/// <list type="table">
/// <listheader><term>Part</term><description>On the list</description></listheader>
/// <item><term>Place</term><description>a statement of its own in a block of a static, not generic GPU method; not in a
/// lambda or a local function</description></item>
/// <item><term>Target</term><description>one level: a new variable, a discard, a local, a by-value parameter, a field of
/// one of these, an element of a one-dimensional array that one of these names</description></item>
/// <item><term>Right side</term><description>a tuple literal, or a tuple read from a variable, a field, an element or a
/// call</description></item>
/// <item><term>Type</term><description>an unmanaged type that is no pointer</description></item>
/// <item><term>Conversion</term><description>none, numeric, or of a constant</description></item>
/// <item><term>Writes inside</term><description><c>=</c>, <c>++</c> and <c>--</c> on what can be a target; no reference
/// is bound, no pattern, no function; no directive but <c>#if</c> and its branches</description></item>
/// </list>
/// </remarks>
internal static class DeconstructionScope
{
    /// <summary>
    /// The feature of the parse options that turns the opening on. It is part of the compilation, so a result with the
    /// switch on is never kept for a compilation with the switch off.
    /// </summary>
    public const string Feature = "curius-open-deconstruction";

    /// <summary>Whether the project of <paramref name="tree"/> asks for the opening.</summary>
    public static bool IsOn(SyntaxTree tree) => tree.Options.Features.ContainsKey(Feature);

    /// <summary>Whether <paramref name="node"/> is a deconstructing assignment, on the list or not.</summary>
    public static bool IsDeconstruction(SyntaxNode node) =>
        node is AssignmentExpressionSyntax
        {
            RawKind: (int)SyntaxKind.SimpleAssignmentExpression,
            Left: TupleExpressionSyntax
                or DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax }
        };

    /// <summary>
    /// The method around <paramref name="node"/> when the list takes the assignment; otherwise null.
    /// </summary>
    public static MethodDeclarationSyntax? FindMethod(AssignmentExpressionSyntax node, SemanticModel model) =>
        node.Parent is ExpressionStatementSyntax { Parent: BlockSyntax } statement &&
        GetEnclosingFunction(statement) is MethodDeclarationSyntax method &&
        IsPlainGpuMethod(method, model) && !HasLastingDirective(statement) && HasOnlyPlainParts(node, model) &&
        HasListedTargets(node.Left, model) && HasListedValues(node, model)
            ? method
            : null;

    private static SyntaxNode? GetEnclosingFunction(SyntaxNode node)
    {
        for (var at = node.Parent; at is not null; at = at.Parent)
        {
            if (at is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax or
                AccessorDeclarationSyntax)
            {
                return at;
            }
        }

        return null;
    }

    private static bool IsPlainGpuMethod(MethodDeclarationSyntax method, SemanticModel model) =>
        model.GetDeclaredSymbol(method) is { IsStatic: true, IsGenericMethod: false } symbol &&
        !symbol.ContainingType.IsGenericType && GpuExecutionSpace.IsGpuFunction(symbol);

    // The opened statements drop the directives inside the statement. Any but those of #if hold for what follows as
    // well: #line changes what [CallerLineNumber] gives, and #pragma warning and #nullable what is reported
    private static bool HasLastingDirective(StatementSyntax statement)
    {
        foreach (var trivia in statement.DescendantTrivia())
        {
            if (trivia.IsDirective && statement.Span.Contains(trivia.Span) &&
                trivia.Kind() is not (SyntaxKind.IfDirectiveTrivia or SyntaxKind.ElifDirectiveTrivia
                    or SyntaxKind.ElseDirectiveTrivia or SyntaxKind.EndIfDirectiveTrivia))
            {
                return true;
            }
        }

        return false;
    }

    // Nothing in the statement holds a function, binds a reference, declares a variable on the right side, or writes to
    // what could not be a target
    private static bool HasOnlyPlainParts(AssignmentExpressionSyntax node, SemanticModel model)
    {
        foreach (var part in node.DescendantNodes())
        {
            var isPlain = part switch
            {
                AnonymousFunctionExpressionSyntax or RefExpressionSyntax or PatternSyntax
                    or QueryExpressionSyntax => false,
                DeclarationExpressionSyntax => part.SpanStart < node.Right.SpanStart,
                AssignmentExpressionSyntax inner => IsTarget(inner.Left, model),
                PrefixUnaryExpressionSyntax before when before.Kind() is SyntaxKind.PreIncrementExpression
                    or SyntaxKind.PreDecrementExpression => IsTarget(before.Operand, model),
                PostfixUnaryExpressionSyntax after when after.Kind() is SyntaxKind.PostIncrementExpression
                    or SyntaxKind.PostDecrementExpression => IsTarget(after.Operand, model),
                _ => true
            };
            if (!isPlain)
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasListedTargets(ExpressionSyntax left, SemanticModel model) => left switch
    {
        DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax declared } =>
            declared.Variables
                .AsStackEnumerable()
                .All(model, static (variable, m) => IsDeclared(variable, m)),
        TupleExpressionSyntax tuple =>
            tuple.Arguments
                .AsStackEnumerable()
                .All(model, static (argument, m) => IsTarget(argument.Expression, m)),
        _ => false
    };

    // As many values as targets (code that is being written can have others), each with a type of its own and only a
    // conversion of the language
    private static bool HasListedValues(AssignmentExpressionSyntax node, SemanticModel model)
    {
        var info = model.GetDeconstructionInfo(node);
        var count = CountTargets(node.Left);
        if (info.Method is not null || info.Nested.Length != count ||
            !info.Nested
                .AsStackEnumerable()
                .All(static element =>
                    element.Method is null && element.Nested.IsEmpty && IsBuiltIn(element.Conversion)
                ))
        {
            return false;
        }

        if (node.Right is TupleExpressionSyntax values)
        {
            return values.Arguments.Count == count && values.Arguments
                .AsStackEnumerable()
                .All(model, static (value, m) => IsListedValue(value.Expression, m));
        }

        return IsRead(node.Right) && model.GetConversion(node.Right).IsIdentity &&
               model.GetTypeInfo(node.Right).Type is INamedTypeSymbol { IsTupleType: true } type &&
               type.TupleElements.Length == count && type.TupleElements
                   .AsStackEnumerable()
                   .All(static element => IsPlain(element.Type));
    }

    private static int CountTargets(ExpressionSyntax left) => left switch
    {
        DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax declared } =>
            declared.Variables.Count,
        TupleExpressionSyntax tuple => tuple.Arguments.Count,
        _ => -1
    };

    private static bool IsListedValue(ExpressionSyntax value, SemanticModel model)
    {
        var type = model.GetTypeInfo(value).Type;
        return value is not TupleExpressionSyntax && IsPlain(type) && IsBuiltIn(model.GetConversion(value)) &&
               (type is not INamedTypeSymbol { IsTupleType: true } || IsRead(value));
    }

    // A tuple that is there already. A conditional or a switch of tuples converts its branches, which a plain statement
    // does not translate yet
    private static bool IsRead(ExpressionSyntax e) => e switch
    {
        ParenthesizedExpressionSyntax inner => IsRead(inner.Expression),
        IdentifierNameSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax => true,
        MemberAccessExpressionSyntax member => member.IsKind(SyntaxKind.SimpleMemberAccessExpression),
        _ => false
    };

    private static bool IsDeclared(VariableDesignationSyntax designation, SemanticModel model) => designation switch
    {
        DiscardDesignationSyntax => true,
        SingleVariableDesignationSyntax variable =>
            model.GetDeclaredSymbol(variable) is ILocalSymbol { IsRef: false } local && IsPlain(local.Type),
        _ => false
    };

    private static bool IsTarget(ExpressionSyntax e, SemanticModel model) => e switch
    {
        DeclarationExpressionSyntax { Designation: SingleVariableDesignationSyntax d } => IsDeclared(d, model),
        IdentifierNameSyntax { Identifier.ValueText: "_" } => model.GetSymbolInfo(e).Symbol is IDiscardSymbol,
        ElementAccessExpressionSyntax element => IsElement(element, model),
        _ => IsPlain(model.GetTypeInfo(e).Type) && IsVariable(e, model)
    };

    // A local or a by-value parameter, or a field of one
    private static bool IsVariable(ExpressionSyntax e, SemanticModel model) => e switch
    {
        IdentifierNameSyntax => model.GetSymbolInfo(e).Symbol is ILocalSymbol { IsRef: false, IsConst: false }
            or IParameterSymbol { RefKind: RefKind.None },
        MemberAccessExpressionSyntax member => member.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                                               model.GetSymbolInfo(member).Symbol is IFieldSymbol
                                               {
                                                   IsStatic: false, IsFixedSizeBuffer: false, RefKind: RefKind.None,
                                                   ContainingType: { IsValueType: true, IsRefLikeType: false }
                                               } && IsVariable(member.Expression, model),
        _ => false
    };

    // a[i] with an array that a variable names, and an index of an integer type
    private static bool IsElement(ElementAccessExpressionSyntax element, SemanticModel model) =>
        element.Expression is IdentifierNameSyntax && IsVariable(element.Expression, model) &&
        model.GetTypeInfo(element.Expression).Type is IArrayTypeSymbol { Rank: 1 } array && IsPlain(array.ElementType) &&
        element.ArgumentList.Arguments
            .AsStackEnumerable()
            .All(model, static (index, m) => index.NameColon is null &&
                                             IsBuiltIn(m.GetConversion(index.Expression)) &&
                                             IsInteger(m.GetTypeInfo(index.Expression).Type)
            );

    private static bool IsInteger(ITypeSymbol? type) =>
        type?.SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64
            or SpecialType.System_UInt64 or SpecialType.System_Byte or SpecialType.System_SByte
            or SpecialType.System_Int16 or SpecialType.System_UInt16;

    // No array, span or pointer: their memory would have to outlive the statement
    private static bool IsPlain(ITypeSymbol? type) =>
        type is { IsUnmanagedType: true, IsRefLikeType: false } and
            not (IPointerTypeSymbol or IFunctionPointerTypeSymbol or ITypeParameterSymbol or IErrorTypeSymbol);

    private static bool IsBuiltIn(Conversion? conversion) =>
        conversion is { IsIdentity: true } or { IsNumeric: true } or { IsConstantExpression: true };
}
