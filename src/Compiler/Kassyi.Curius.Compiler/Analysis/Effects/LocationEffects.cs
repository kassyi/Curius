namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The cases of <see cref="EffectWalker.AddLocation"/>: each adds the reads that find a location (indices,
/// receivers) and returns the variable the location belongs to, without reading or writing the location itself.
/// </summary>
internal static class LocationEffects
{
    public static EffectRoot AddConditional(
        ref EffectWalker walker,
        ConditionalExpressionSyntax conditional
    )
    {
        OperatorEffects.AddTruthTest(ref walker, conditional);
        walker.AddValue(conditional.Condition);
        var whenTrue = walker.AddLocation(conditional.WhenTrue);
        var whenFalse = walker.AddLocation(conditional.WhenFalse);
        return EffectRoot.Combine(whenTrue, whenFalse);
    }

    public static EffectRoot AddDeclaration(
        ref EffectWalker walker,
        SingleVariableDesignationSyntax designation
    ) =>
        walker.Model.GetDeclaredSymbol<ILocalSymbol>(designation) is { } declared
            ? RootOfVariable(ref walker, declared)
            : new EffectRoot(designation.Identifier.ValueText);

    public static EffectRoot AddIdentifier(
        ref EffectWalker walker,
        IdentifierNameSyntax identifier
    ) =>
        walker.Model.GetSymbol(identifier) is { } symbol
            ? RootOfSymbol(ref walker, symbol)
            : new EffectRoot(identifier.Identifier.ValueText);

    // A static member is memory; a field of a struct is part of the struct; a member of anything else is memory
    public static EffectRoot AddMember(
        ref EffectWalker walker,
        MemberAccessExpressionSyntax access
    )
    {
        var model = walker.Model;
        var member = model.GetSymbol(access) ?? model.GetSymbol(access.Name);
        if (member is IFieldSymbol { IsStatic: true } or IPropertySymbol { IsStatic: true })
        {
            return new EffectRoot(null);
        }

        // Reading a ref field finds a location outside the struct
        if (member is not IFieldSymbol { RefKind: not RefKind.None } &&
            model.GetTypeSymbol(access.Expression) is { IsReferenceType: false } &&
            access.Expression is not ThisExpressionSyntax)
        {
            return walker.AddReceiver(access.Expression);
        }

        walker.AddValue(access.Expression);
        return new EffectRoot(null);
    }

    // An element of a struct (an inline array, a fixed-size buffer) is part of the struct; any other element is memory
    public static EffectRoot AddElement(
        ref EffectWalker walker,
        ElementAccessExpressionSyntax element
    )
    {
        if (AliasWalk.IsPartOfReceiver(element, walker.Model) && element.Expression is not ThisExpressionSyntax)
        {
            var receiver = walker.AddReceiver(element.Expression);
            walker.AddArgumentValues(element.ArgumentList.Arguments);
            return receiver;
        }

        // The type of a fixed-size buffer is a pointer, but its elements are a part of the struct that holds it
        if (element.Expression is MemberAccessExpressionSyntax buffer &&
            walker.Model.GetSymbol(buffer) is IFieldSymbol { IsFixedSizeBuffer: true })
        {
            var holder = walker.AddLocation(buffer);
            walker.AddArgumentValues(element.ArgumentList.Arguments);
            return holder;
        }

        walker.AddValue(element.Expression);
        walker.AddArgumentValues(element.ArgumentList.Arguments);
        return new EffectRoot(null);
    }

    public static EffectRoot AddIndirection(
        ref EffectWalker walker,
        PrefixUnaryExpressionSyntax indirection
    )
    {
        walker.AddValue(indirection.Operand);
        return new EffectRoot(null);
    }

    // Any other expression: a value, whose location is memory
    public static EffectRoot AddValue(ref EffectWalker walker, ExpressionSyntax expression)
    {
        walker.AddValue(expression);
        return new EffectRoot(null);
    }

    // A non-ref local or by-value parameter as itself (RootOfVariable), anything else as memory. Finding the location
    // of a ref variable reads which variable it is bound to (RefBindings)
    public static EffectRoot RootOfSymbol(ref EffectWalker walker, ISymbol symbol)
    {
        switch (symbol)
        {
            case ILocalSymbol { IsRef: false } local:
                return RootOfVariable(ref walker, local);
            case IParameterSymbol { RefKind: RefKind.None } parameter:
                return RootOfVariable(ref walker, parameter);
            case IParameterSymbol context when FindMacroContext(context, walker.Model.Compilation) is { } passed:
                return passed;
            // Naming a ref field of this reads which location it refers to
            case IFieldSymbol { IsStatic: false, RefKind: not RefKind.None }:
                walker.Reads.Memory = true;
                return new EffectRoot(null);
            default:
                if (RefBindings.IsReboundInExpression(symbol, walker.Model.Compilation))
                {
                    walker.Reads.Add(symbol);
                }

                return new EffectRoot(null);
        }
    }

    /// <summary>
    /// <c>Gpu.ForUnroll(ref x, ..., (ref int p, int i) =&gt; ...)</c>: the body is expanded in place, so <c>p</c> is
    /// <c>x</c>, not some memory. The context of a macro inside another macro is found the same way.
    /// <see langword="null"/> when <paramref name="parameter"/> is not such a context.
    /// </summary>
    public static EffectRoot? FindMacroContext(IParameterSymbol parameter, Compilation compilation)
    {
        if (parameter.ContainingSymbol is not IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } ||
            parameter.DeclaringSyntaxReferences is not [var reference, ..] ||
            !compilation.ContainsSyntaxTree(reference.SyntaxTree) ||
            reference.GetSyntax().FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>() is not
                { Parent: ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax macro } })
        {
            return null;
        }

        var model = compilation.GetCachedSemanticModel(reference.SyntaxTree);
        if (model.GetSymbolInfo(macro).Symbol is not IMethodSymbol method || !GpuMacroClassifier.Classify(method).HasBody)
        {
            return null;
        }

        // [WHY] With several references the parameter may be any of them
        EffectRoot? context = null;
        foreach (var argument in macro.ArgumentList.Arguments)
        {
            if (!argument.RefKindKeyword.IsKind(SyntaxKind.None))
            {
                var root = new EffectWalker(model).AddLocation(argument.Expression);
                context = context is { } other ? EffectRoot.Combine(other, root) : root;
            }
        }

        // p = ref *q: from there on p is memory, before it the variable
        return context is { } variable && RefBindings.IsRebound(parameter)
            ? EffectRoot.Combine(variable, new EffectRoot(null))
            : context;
    }

    // A local or by-value parameter, or memory when it has another name (AliasedVariables)
    private static EffectRoot RootOfVariable(ref EffectWalker walker, ISymbol variable) =>
        AliasedVariables.Contains(variable, walker.Model.Compilation)
            ? new EffectRoot(null)
            : new EffectRoot(variable);
}
