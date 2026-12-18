namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Whether code of the member that declares a local or a parameter can change it after its declaration: an assignment
/// (also of one of its fields, or in a tuple), an increment, a <c>ref</c> / <c>out</c> argument, a <c>ref</c> or
/// address taken of it or of one of its fields, or a call of a struct member that is not readonly on it. Lambdas and
/// local functions of the member are included. An element of an array the variable holds is not the variable.
/// </summary>
/// <remarks>
/// <see cref="IsWritten"/> answers for the null-check proofs. <see cref="FindChanges"/> is the stricter question of the
/// lambda capture: whether the variable can differ from the value it had at its declaration, which also counts the
/// reads that may write (a getter or an indexer of a struct that is not readonly, a member of a type parameter, a call
/// that returns a reference into the struct), the elements of a struct that is an inline array, and the implicit
/// <c>Dispose()</c> of a <c>using</c> variable.
/// </remarks>
internal static class VariableWrites
{
    private static readonly PerCompilationSymbolCache<ISymbol, bool> s_written = new();
    private static readonly PerCompilationSymbolCache<ISymbol, VariableChanges> s_changes = new();

    /// <summary>Whether <paramref name="variable"/> may change after its declaration.</summary>
    public static bool IsWritten(ISymbol variable, Compilation compilation)
    {
        return s_written.For(compilation).GetOrAdd(variable, v => FindWrite(v, compilation));
    }

    /// <summary>
    /// The nodes of the member of <paramref name="variable"/> that may change it after its declaration, in the strict
    /// sense of the remarks; an empty array when none can.
    /// </summary>
    public static VariableChanges FindChanges(ISymbol variable, Compilation compilation)
    {
        return s_changes.For(compilation).GetOrAdd(variable, v => CollectChanges(v, compilation));
    }

    private static VariableChanges CollectChanges(ISymbol variable, Compilation compilation)
    {
        var owner = variable.ContainingSymbol.GetDeclaringMember();
        if (owner is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            // The member is unknown: treat the variable as changed
            return new VariableChanges(IsUnknown: true, []);
        }

        var changes = ImmutableArray.CreateBuilder<SyntaxNode>();
        var referenceLeaves = false;
        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax();
            var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
            var nodes = declaration.DescendantNodes()
                .AsStackEnumerable()
                .ToArray();
            var targets = FindTargets(variable, nodes, model);
            foreach (var node in nodes)
            {
                foreach (var target in targets)
                {
                    if (WritesVariable(node, target, model, strict: true) ||
                        ChangesVariableStrictly(node, target, model))
                    {
                        changes.Add(node);
                        referenceLeaves |= ReferenceLeaves(node, model);
                        break;
                    }
                }
            }
        }

        if (IsUsingVariableWithWritingDispose(variable))
        {
            changes.Add(variable.DeclaringSyntaxReferences[0].GetSyntax());
        }

        // A reference that the analysis does not follow can write the variable at any later point: the variable counts
        // as changed
        return new VariableChanges(referenceLeaves, changes.ToImmutable());
    }

    // The variable and the ref locals that stand for it or for one of its fields (ref int r = ref x; ref int f = ref
    // s.X; foreach (ref int e in buffer) over an inline array), also through another ref local: a write through one of
    // them is a write to the variable
    private static ImmutableArray<ISymbol> FindTargets(ISymbol variable, SyntaxNode[] nodes, SemanticModel model)
    {
        // Most methods have no ref local, so the builder is made when the first one is found
        ImmutableArray<(SyntaxNode Declaration, ExpressionSyntax Source)>.Builder? refLocals = null;
        foreach (var node in nodes)
        {
            if (node is VariableDeclaratorSyntax { Initializer.Value: RefExpressionSyntax initializer })
            {
                refLocals ??= ImmutableArray.CreateBuilder<(SyntaxNode Declaration, ExpressionSyntax Source)>();
                refLocals.Add((node, initializer.Expression));
            }
            else if (node is ForEachStatementSyntax
                     {
                         Type: RefTypeSyntax { ReadOnlyKeyword.RawKind: 0 } or
                         ScopedTypeSyntax { Type: RefTypeSyntax { ReadOnlyKeyword.RawKind: 0 } }
                     } loop &&
                     IsInlineArray(loop.Expression, model))
            {
                refLocals ??= ImmutableArray.CreateBuilder<(SyntaxNode Declaration, ExpressionSyntax Source)>();
                refLocals.Add((loop, loop.Expression));
            }
        }

        if (refLocals is null)
        {
            return [variable];
        }

        // Each ref local declares one symbol, so the variable and one alias per ref local are the most that can be
        // added
        var targets = ImmutableArray.CreateBuilder<ISymbol>(refLocals.Count + 1);
        targets.Add(variable);
        for (var added = true; added;)
        {
            added = false;
            for (var i = 0; i < refLocals.Count; i++)
            {
                var (declaration, source) = refLocals[i];
                if (FindNewAlias(declaration, source, targets, model) is { } alias)
                {
                    targets.Add(alias);
                    added = true;
                }
            }
        }

        return targets.ToImmutable();
    }

    private static bool IsInlineArray(ExpressionSyntax expression, SemanticModel model) =>
        model.GetTypeInfo(expression).Type is { IsValueType: true } type && type.HasAttribute(KnownAttributes.InlineArray);

    // Whether an expression makes a writable Span over the elements of an inline array: buffer[..], (Span<int>)buffer
    private static bool IsSpanOverInlineArray(ExpressionSyntax expression, ExpressionSyntax source, SemanticModel model) =>
        SpanWriteClassifier.IsWritableSpan(model.GetTypeInfo(expression).Type) && IsInlineArray(source, model);

    // Whether C# converts an inline array to a writable Span where it is used: Span<int> s = buffer, Fill(holder.Buffer)
    private static bool IsInlineArrayConvertedToSpan(ExpressionSyntax expression, SemanticModel model) =>
        SpanWriteClassifier.IsWritableSpan(model.GetTypeInfo(expression).ConvertedType) && IsInlineArray(expression, model);

    // The ref local that a declaration makes of one of the targets, when it is not one of them yet. An element of a
    // struct (an inline array) is part of the target, as in the strict question that follows the aliases
    private static ILocalSymbol? FindNewAlias(
        SyntaxNode declaration, ExpressionSyntax source, ImmutableArray<ISymbol>.Builder targets, SemanticModel model)
    {
        if (model.GetDeclaredSymbol(declaration) is not ILocalSymbol { IsRef: true } alias ||
            targets.AsStackEnumerable().Any(alias, static (t, a) => SymbolEqualityComparer.Default.Equals(t, a)))
        {
            return null;
        }

        foreach (var target in targets)
        {
            if (TargetsVariable(source, target, model, strictElements: true))
            {
                return alias;
            }
        }

        return null;
    }

    // Whether a change hands out a reference to the variable that the analysis does not follow: the address, a ref that
    // is not the initializer of a ref local, a call that returns a reference or a ref struct (the callee can keep the
    // reference that it receives), an inline array that becomes a Span
    private static bool ReferenceLeaves(SyntaxNode node, SemanticModel model) => node switch
    {
        PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression } => true,
        RefExpressionSyntax { Parent: EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } } =>
            model.GetDeclaredSymbol(declarator) is not ILocalSymbol { IsRef: true },
        RefExpressionSyntax => true,
        ArgumentSyntax { Parent.Parent: { } call } => model.GetSymbol(call) is not IMethodSymbol callee ||
            ReturnsReference(callee),
        InvocationExpressionSyntax invocation => model.GetSymbol(invocation) is not IMethodSymbol callee ||
            ReturnsReference(callee),
        MemberAccessExpressionSyntax member => model.GetSymbol(member) is IPropertySymbol { ReturnsByRef: true } ||
            IsInlineArrayConvertedToSpan(member, model),
        ElementAccessExpressionSyntax element => model.GetSymbol(element) is IPropertySymbol { ReturnsByRef: true } ||
            IsSpanOverInlineArray(element, element.Expression, model) || IsInlineArrayConvertedToSpan(element, model),
        CastExpressionSyntax cast => IsSpanOverInlineArray(cast, cast.Expression, model),
        IdentifierNameSyntax => true,
        _ => false
    };

    // A callee that gives back a reference, or a value that can hold one, from the references it receives
    private static bool ReturnsReference(IMethodSymbol callee) =>
        callee.ReturnsByRef || callee.ReturnsByRefReadonly || callee.ReturnType.IsRefLikeType ||
        (callee.MethodKind == MethodKind.Constructor && callee.ContainingType.IsRefLikeType) ||
        callee.Parameters.AsStackEnumerable().Any(static p => p.RefKind != RefKind.None && p.Type.IsRefLikeType);

    private static bool FindWrite(ISymbol variable, Compilation compilation)
    {
        var owner = variable.ContainingSymbol.GetDeclaringMember();
        if (owner is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            return true;
        }

        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax();
            var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
            foreach (var node in declaration.DescendantNodes())
            {
                if (WritesVariable(node, variable, model))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool WritesVariable(SyntaxNode node, ISymbol variable, SemanticModel model, bool strict = false)
        => node switch
    {
        AssignmentExpressionSyntax assignment => TargetsVariable(assignment.Left, variable, model, strict),
        PrefixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression or
            (int)SyntaxKind.AddressOfExpression
        } prefix => TargetsVariable(prefix.Operand, variable, model, strict),
        PostfixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
        } postfix => TargetsVariable(postfix.Operand, variable, model, strict),
        ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword } argument =>
            TargetsVariable(argument.Expression, variable, model, strict),
        RefExpressionSyntax refExpression => TargetsVariable(refExpression.Expression, variable, model, strict),
        // A struct member that is not readonly may write the fields of its receiver
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } invocation =>
            model.GetSymbol(invocation) is IMethodSymbol { IsStatic: false, IsReadOnly: false, ContainingType.IsValueType: true } &&
            TargetsReceiver(member.Expression, variable, model, strict),
        _ => false
    };

    // The nodes that only the strict question counts
    private static bool ChangesVariableStrictly(SyntaxNode node, ISymbol variable, SemanticModel model)
    {
        switch (node)
        {
            // An inline array that becomes a writable Span: the variable, a field of it (v.Buffer) or an element (v[0])
            case IdentifierNameSyntax identifier:
                return identifier.Identifier.ValueText == variable.Name &&
                       IsInlineArrayConvertedToSpan(identifier, model) &&
                       model.GetSymbol(identifier).IsEqualTo(variable);
            case MemberAccessExpressionSyntax or ElementAccessExpressionSyntax
                when IsInlineArrayConvertedToSpan((ExpressionSyntax)node, model):
                return TargetsReceiver((ExpressionSyntax)node, variable, model, strictElements: true);
            // A getter of a struct that is not readonly may write the struct: v.P, also a member of an interface that a
            // type parameter stands for (a struct type argument runs its own getter on the variable)
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member:
                return model.GetSymbol(member) is IPropertySymbol { IsStatic: false,
                    GetMethod.IsReadOnly: false } property &&
                       (property.ContainingType.IsValueType ||
                        model.GetTypeInfo(member.Expression).Type is ITypeParameterSymbol) &&
                       TargetsReceiver(member.Expression, variable, model, strictElements: true);
            // A getter or a ref-returning indexer of a struct: v[i]
            case ElementAccessExpressionSyntax element when IsSpanOverInlineArray(element, element.Expression, model):
                return TargetsReceiver(element.Expression, variable, model, strictElements: true);
            case CastExpressionSyntax cast when IsSpanOverInlineArray(cast, cast.Expression, model):
                return TargetsReceiver(cast.Expression, variable, model, strictElements: true);
            case ElementAccessExpressionSyntax element:
                return model.GetSymbol(element) is IPropertySymbol { IsStatic: false } indexer &&
                       (indexer.ContainingType.IsValueType ||
                        model.GetTypeInfo(element.Expression).Type is ITypeParameterSymbol) &&
                       (indexer.ReturnsByRef || indexer.GetMethod is { IsReadOnly: false }) &&
                       TargetsReceiver(element.Expression, variable, model, strictElements: true);
            case InvocationExpressionSyntax invocation:
                return InvocationChangesVariable(invocation, variable, model, strictElements: true);
            case ArgumentSyntax argument:
                // A value passed as in (or by default to an in parameter) of a call that returns a writable reference
                // is the source of a reference that the caller may write through
                return argument.Parent?.Parent is InvocationExpressionSyntax call &&
                       model.GetSymbol(call) is IMethodSymbol { ReturnsByRef: true } callee &&
                       (argument.RefKindKeyword.IsKind(SyntaxKind.InKeyword) ||
                        (argument.RefKindKeyword.IsKind(SyntaxKind.None) &&
                         FindParameterOf(callee, call,
                             argument) is { RefKind: RefKind.In or RefKind.RefReadOnlyParameter })) &&
                       TargetsReceiver(argument.Expression, variable, model, strictElements: true);
            default:
                return false;
        }
    }

    private static bool InvocationChangesVariable(InvocationExpressionSyntax invocation, ISymbol variable,
        SemanticModel model,
        bool strictElements)
    {
        if (model.GetSymbol(invocation) is not IMethodSymbol method)
        {
            return false;
        }

        // v.M() where M is declared on a type parameter, returns a reference into the struct, or is a reduced extension
        // method that takes its receiver by ref (a member of an extension block included)
        if (invocation.Expression is MemberAccessExpressionSyntax member)
        {
            var receiverType = model.GetTypeInfo(member.Expression).Type;
            var changesReceiver =
                (receiverType is ITypeParameterSymbol && !method.IsReadOnly) ||
                (!method.IsStatic && method.ReturnsByRef && method.ContainingType.IsValueType) ||
                method.ReducedFrom is { Parameters: [{ RefKind: RefKind.Ref }, ..] } ||
                (!method.IsStatic && ExtensionBlocks.IsExtensionBlock(method.ContainingType) &&
                    receiverType is { IsValueType: true });
            return changesReceiver && TargetsReceiver(member.Expression, variable, model, strictElements);
        }

        return false;
    }

    private static IParameterSymbol? FindParameterOf(IMethodSymbol method, InvocationExpressionSyntax call,
        ArgumentSyntax argument)
    {
        var arguments = call.ArgumentList.Arguments;
        var index = arguments.IndexOf(argument);
        if (index < 0)
        {
            return null;
        }

        if (argument.NameColon is { } named)
        {
            return method.Parameters
                .AsStackEnumerable()
                .FirstOrDefault(named.Name.Identifier.ValueText, static (p, name) => p.Name == name);
        }

        return index < method.Parameters.Length ? method.Parameters[index] : null;
    }

    // A using variable of a struct whose Dispose is not readonly: the end of the scope writes it
    private static bool IsUsingVariableWithWritingDispose(ISymbol variable)
    {
        if (variable is not ILocalSymbol { Type: { IsValueType: true } type } ||
            variable.DeclaringSyntaxReferences.Length == 0 ||
            variable.DeclaringSyntaxReferences[0].GetSyntax() is not VariableDeclaratorSyntax
            {
                Parent: VariableDeclarationSyntax declaration
            })
        {
            return false;
        }

        var isUsing = declaration.Parent is LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 } or
            UsingStatementSyntax;
        return isUsing &&
               (type.GetMembers("Dispose")
                    .AsStackEnumerable()
                    .Any(static m => m is IMethodSymbol { Parameters.Length: 0, IsStatic: false, IsReadOnly: false }) ||
                IsDisposeImplementedWithoutReadonly(type));
    }

    // The explicit implementation of IDisposable.Dispose is named after the interface, so the members above miss it
    private static bool IsDisposeImplementedWithoutReadonly(ITypeSymbol type)
    {
        foreach (var contract in type.AllInterfaces)
        {
            if (contract.SpecialType != SpecialType.System_IDisposable)
            {
                continue;
            }

            foreach (var member in contract.GetMembers("Dispose"))
            {
                if (type.FindImplementationForInterfaceMember(member) is IMethodSymbol { IsReadOnly: false })
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether the receiver of a member, or the value passed by reference, is the variable or a chain of fields from it:
    // a property that returns by value gives a copy, which a member called on it cannot change
    private static bool TargetsReceiver(ExpressionSyntax receiver, ISymbol variable, SemanticModel model,
        bool strictElements = false) =>
        !IsPropertyCopy(receiver.UnwrapParentheses(), model) &&
        TargetsVariable(receiver, variable, model, strictElements);

    // A property or indexer that returns by value: what it gives is a copy, not a part of its receiver
    private static bool IsPropertyCopy(ExpressionSyntax expression, SemanticModel model) =>
        expression is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax &&
        model.GetSymbol(expression) is IPropertySymbol { ReturnsByRef: false, ReturnsByRefReadonly: false };

    // Whether target is the variable or a chain of fields from it (a tuple names each of its elements). The chain stops at
    // a property that returns by value, whose copy is not the variable; a field and a reference that a property returns
    // are followed
    private static bool TargetsVariable(ExpressionSyntax target, ISymbol variable, SemanticModel model,
        bool strictElements = false)
    {
        target = target.UnwrapParentheses();
        if (target is TupleExpressionSyntax tuple)
        {
            foreach (var argument in tuple.Arguments)
            {
                if (TargetsVariable(argument.Expression, variable, model, strictElements))
                {
                    return true;
                }
            }

            return false;
        }

        while (true)
        {
            if (target is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access)
            {
                target = access.Expression.UnwrapParentheses();
                if (IsPropertyCopy(target, model))
                {
                    return false;
                }
            }
            else if (strictElements && target is ElementAccessExpressionSyntax element &&
                     model.GetTypeInfo(element.Expression).Type is { IsValueType: true } elementOwner &&
                     !elementOwner.IsArrayLikeType() && elementOwner is not IPointerTypeSymbol)
            {
                // An element of a struct (its indexer, an inline array) is part of the variable; an element of an
                // array or a span is not
                target = element.Expression.UnwrapParentheses();
                if (IsPropertyCopy(target, model))
                {
                    return false;
                }
            }
            else
            {
                break;
            }
        }

        return target is IdentifierNameSyntax identifier &&
               identifier.Identifier.ValueText == variable.Name &&
               model.GetSymbol(identifier).IsEqualTo(variable);
    }
}
