using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>A struct member that a kernel reaches and whose managed copy cannot be written (GSH0140).</summary>
/// <param name="Member">The member whose copy is needed.</param>
/// <param name="Reason">Why it cannot be written, as the end of a sentence that starts with "it".</param>
/// <param name="Site">The node that reaches it: a <c>using</c>, or a call of <c>Dispose</c>.</param>
internal readonly record struct ManagedMemberObstacle(IMethodSymbol Member, string Reason, SyntaxNode Site);

/// <summary>
/// The forms that G# cannot write a managed copy of a struct member for (GSH0140), found in the body of the member
/// (<see cref="FindInBody"/>), at the place that calls it (<see cref="FindAtSite"/>), and on the way from a kernel
/// (<see cref="FindReachable"/>).
/// </summary>
/// <remarks>
/// [WHY] The copy lives in a static class beside the struct and takes the struct by reference as <c>this</c>. It names
/// what the user's body names through that class, so it cannot reach a member that is private to the struct unless
/// the stub of <see cref="ManagedAccessorSet"/> does, and it cannot capture the reference in a lambda.
/// </remarks>
internal static class ManagedMemberObstacles
{
    /// <summary>
    /// Why the body of <paramref name="member"/> cannot be copied into the holder of <paramref name="plan"/>, or
    /// <see langword="null"/> when it can.
    /// </summary>
    public static string? FindInBody(IMethodSymbol member, ManagedHolderPlan plan, Compilation compilation)
    {
        if (!member.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return "it has no body in this assembly";
        }

        if (FileLocalNames.FindOwnName(member, compilation) is { } fileLocal)
        {
            return $"its body names the file-local type '{TypeLayoutCalculator.FormatTypeName(fileLocal)}', " +
                   "which generated code cannot name";
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        var self = member.ContainingType.OriginalDefinition;
        foreach (var node in declaration.DescendantNodes())
        {
            if (node is ThisExpressionSyntax or BaseExpressionSyntax && IsInClosure(node, declaration))
            {
                return ClosureReason;
            }

            if (node is not SimpleNameSyntax name || IsInNameof(name, model) || model.GetSymbol(name) is not { } symbol)
            {
                continue;
            }

            if (IsMemberOf(symbol, self))
            {
                // A member of the struct is read through the reference that the copy takes, which a lambda cannot capture
                if (!symbol.IsStatic && IsImplicitSelfPosition(name) && IsInClosure(name, declaration))
                {
                    return ClosureReason;
                }
            }
            else if (symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } constructor } &&
                     SymbolEqualityComparer.Default.Equals(constructor.ContainingType.OriginalDefinition, self))
            {
                return "its body reads a parameter of the primary constructor, which a copy cannot reach";
            }

            if (symbol is ILocalSymbol or IParameterSymbol or ITypeParameterSymbol or INamespaceSymbol or ILabelSymbol or
                IRangeVariableSymbol or IDiscardSymbol or IAliasSymbol or IPreprocessingSymbol or IMethodSymbol
                {
                    MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction
                })
            {
                continue;
            }

            if (!CanReach(symbol, self, plan, compilation))
            {
                return $"its body names '{symbol.Name}', which generated code outside the struct cannot reach";
            }
        }

        return null;
    }

    /// <summary>
    /// Why the call that <paramref name="site"/> makes of <paramref name="member"/> cannot be routed to the copy, or
    /// <see langword="null"/> when it can: a call of <c>Dispose</c> needs a receiver that the copy takes by reference.
    /// </summary>
    public static string? FindAtSite(SyntaxNode site, SemanticModel model)
    {
        if (site is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } &&
            !IsRefReceiver(access.Expression, model))
        {
            return "the receiver of the call is not a variable that the copy can take by reference";
        }

        return null;
    }

    /// <summary>
    /// The first struct member whose copy is needed and cannot be written that <paramref name="root"/> (a kernel or a
    /// device function) reaches through its device functions and the copies of the members it routes, or
    /// <see langword="null"/>.
    /// </summary>
    public static ManagedMemberObstacle? FindReachable(IMethodSymbol root, Compilation compilation) =>
        FindReachable(root.OriginalDefinition, compilation, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default));

    /// <summary>
    /// Whether <paramref name="receiver"/> names a variable that can be passed by <c>ref</c>: a local, a parameter that is
    /// not <c>in</c>, a field that is not <c>readonly</c>, an array element, or <c>this</c> where it is not readonly.
    /// </summary>
    public static bool IsRefReceiver(ExpressionSyntax receiver, SemanticModel model) =>
        model.GetSafeOperation(receiver) is { } operation && IsWritableVariable(operation, model);

    private static bool IsWritableVariable(IOperation operation, SemanticModel model) => operation switch
    {
        IParenthesizedOperation parenthesized => IsWritableVariable(parenthesized.Operand, model),
        ILocalReferenceOperation local => !local.Local.IsConst && local.Local.RefKind != RefKind.RefReadOnly,
        IParameterReferenceOperation parameter => parameter.Parameter.RefKind != RefKind.In,
        IFieldReferenceOperation field => !field.Field.IsConst && !field.Field.IsReadOnly &&
                                          (field.Field.IsStatic || field.Instance is null ||
                                           field.Instance.Type is { IsReferenceType: true } ||
                                           IsWritableVariable(field.Instance, model)),
        IArrayElementReferenceOperation => true,
        IInstanceReferenceOperation { Type: { IsValueType: true } } instance =>
            model.GetEnclosingSymbol(instance.Syntax.SpanStart) is IMethodSymbol { IsReadOnly: false } enclosing &&
            !enclosing.ContainingType.IsReadOnly,
        IInstanceReferenceOperation => true,
        _ => false
    };

    private const string ClosureReason =
        "its body uses the struct inside a lambda or local function, which a copy that takes the struct by reference cannot capture";

    private static ManagedMemberObstacle? FindReachable(IMethodSymbol method, Compilation compilation,
        HashSet<IMethodSymbol> visited)
    {
        if (!visited.Add(method) ||
            !method.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree) ||
            !declaration.HasBody())
        {
            return null;
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        foreach (var node in declaration.DescendantNodes())
        {
            if (ManagedMemberAnalysis.GetReachedMember(node, model) is { } member)
            {
                var route = ManagedMemberRoutes.Of(member, compilation);
                if (route.Form == ManagedRouteForm.Unavailable)
                {
                    return new ManagedMemberObstacle(member, route.UnavailableReason ?? "", node);
                }

                if (route.Form == ManagedRouteForm.StaticDispose)
                {
                    if (FindAtSite(node, model) is { } siteReason)
                    {
                        return new ManagedMemberObstacle(member, siteReason, node);
                    }

                    if (FindReachable(member, compilation, visited) is { } deeper)
                    {
                        return deeper;
                    }
                }
            }
            else if (node is SimpleNameSyntax &&
                     model.GetSymbolInfo(node).Symbol is IMethodSymbol callee &&
                     ManagedVersionAnalysis.GetDefinition(callee) is var definition &&
                     definition.HasAttribute(KnownAttributes.GpuDeviceFunction) &&
                     FindReachable(definition, compilation, visited) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static bool IsMemberOf(ISymbol symbol, INamedTypeSymbol self) =>
        symbol is IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary } &&
        SymbolEqualityComparer.Default.Equals(symbol.ContainingType?.OriginalDefinition, self);

    // Whether the copy can name the symbol: it is reachable from the holder, or it is an instance field or auto-property
    // of the struct, which a stub reaches
    private static bool CanReach(ISymbol symbol, INamedTypeSymbol self, ManagedHolderPlan plan, Compilation compilation)
    {
        if (plan.CanName(symbol, compilation))
        {
            return true;
        }

        return symbol switch
        {
            IFieldSymbol { IsStatic: false, IsConst: false } field when IsMemberOf(field, self) =>
                CanNameType(field.Type, plan, compilation),
            IPropertySymbol { IsStatic: false } property when IsMemberOf(property, self) &&
                                                              StructAbiMembers.TryGetBackingField(property, out _) =>
                CanNameType(property.Type, plan, compilation),
            _ => false
        };
    }

    private static bool CanNameType(ITypeSymbol type, ManagedHolderPlan plan, Compilation compilation) => type switch
    {
        IArrayTypeSymbol array => CanNameType(array.ElementType, plan, compilation),
        IPointerTypeSymbol pointer => CanNameType(pointer.PointedAtType, plan, compilation),
        INamedTypeSymbol named => plan.CanName(named, compilation) &&
                                  named.TypeArguments.AsStackEnumerable()
                                      .All((plan, compilation), static (t, s) => CanNameType(t, s.plan, s.compilation)),
        _ => true
    };

    private static bool IsInClosure(SyntaxNode node, SyntaxNode body)
    {
        for (var current = node.Parent; current is not null && current != body; current = current.Parent)
        {
            if (current is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the name stands where an instance member of the enclosing type is read through an implicit <c>this</c>:
    /// not after a qualifier, not the label of an argument, and not the member that an object initializer sets.
    /// </summary>
    internal static bool IsImplicitSelfPosition(SimpleNameSyntax name) => name.Parent switch
    {
        MemberAccessExpressionSyntax access => access.Name != name,
        QualifiedNameSyntax qualified => qualified.Right != name,
        MemberBindingExpressionSyntax or AliasQualifiedNameSyntax or NameColonSyntax or NameEqualsSyntax => false,
        AssignmentExpressionSyntax
        {
            Parent: InitializerExpressionSyntax
            {
                Parent: BaseObjectCreationExpressionSyntax or WithExpressionSyntax
            }
        } assignment => assignment.Left != name,
        _ => true
    };

    private static bool IsInNameof(SyntaxNode node, SemanticModel model)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is InvocationExpressionSyntax invocation && NameofOperator.Is(invocation, model))
            {
                return true;
            }

            if (current is StatementSyntax or MemberDeclarationSyntax)
            {
                return false;
            }
        }

        return false;
    }
}
