namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Decides, for every use of a member of its own struct in the body of a managed copy (CURI0134), whether the copy can
/// spell it with the meaning C# gives it. <see cref="ManagedMemberObstacles.FindInBody"/> asks it to report the struct
/// that has no copy, and <see cref="ManagedExecutionRewriter"/> asks it again to write the copy, so that they cannot
/// disagree.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] The copy is a static method in a class beside the struct, which takes the struct by reference as
/// <c>__curius_copy_self</c>. It names what the holder can name, and reaches a field or an auto-property that it cannot
/// name through an <c>[UnsafeAccessor]</c> stub that takes the struct by <c>in</c>. Every other use is refused: the list
/// below is the definition, and a form that it does not name is an obstacle.
/// </para>
/// <para>
/// The member that the holder cannot name (private, or protected) is, by kind and access:
/// </para>
/// <list type="bullet">
/// <item><description>Instance field (mutable or readonly, not const, not a ref field): a stub that returns it by reference
/// (<c>ref</c>), for a read, a call on it, a store, a compound store, <c>++</c>, a deconstruction target, an
/// <c>in</c> argument and a by-reference operator macro operand.</description></item>
/// <item><description>Instance auto-property (<c>{ get; set; }</c>, <c>{ get; init; }</c>, <c>{ get; }</c>): a read goes
/// through the stub of its getter, which returns a copy (a call that changes the struct, and a pass to an
/// <c>in</c> parameter, work on the copy as in C#); what stores into it (<c>=</c>, <c>op=</c>, <c>++</c>, <c>??=</c>,
/// a deconstruction target) goes to its backing field by reference; a by-reference operator macro operand is its
/// backing field (<see cref="ManagedOperatorMacroExpander"/>).</description></item>
/// <item><description>Anything else is an obstacle: a property with an accessor body (a <c>field</c> keyword body or a
/// computed property, whose getter or setter a stub would skip or call on the wrong variable), an indexer, a static
/// member, a const, a method, an event, a constructor, a nested type.</description></item>
/// </list>
/// <para>
/// A stub takes the struct by <c>in</c>, so it needs a variable: the implicit <c>this</c>, <c>this.</c>, or a
/// <c>receiver.member</c> whose receiver is a variable (a local, a parameter, a field of a variable, a ref local). A
/// value (the result of a call, a cast, a conditional), a <c>?.</c> or <c>-&gt;</c> access, and the member that an
/// object initializer or a <c>with</c> expression sets (a name that the holder cannot qualify) are obstacles.
/// </para>
/// <para>
/// A member that the holder can name is written by its name, unless it is a property that the use stores into or reads
/// through an accessor that the holder cannot name (<c>public int N { get; private set; }</c> stored to): an
/// obstacle.
/// </para>
/// </remarks>
internal static class ManagedSelfMemberUses
{
    /// <summary>
    /// How the copy writes the use of <paramref name="symbol"/>, a member of the struct that the copy belongs to, that the
    /// name <paramref name="name"/> makes.
    /// </summary>
    /// <param name="name">The name that refers to the member: an identifier, or the right side of a member access.</param>
    /// <param name="symbol">The member that <paramref name="name"/> binds to.</param>
    /// <param name="plan">The holder that the copy is written into.</param>
    /// <param name="model">The model of the tree that holds <paramref name="name"/>.</param>
    /// <param name="compilation">The compilation.</param>
    public static ManagedSelfMemberUse Decide(SimpleNameSyntax name, ISymbol symbol, ManagedHolderPlan plan,
        SemanticModel model, Compilation compilation)
    {
        ExpressionSyntax use = name.Parent is MemberAccessExpressionSyntax access && access.Name == name
            ? access
            : name;
        if (plan.CanName(symbol, compilation))
        {
            return UsesInaccessibleAccessor(symbol, use, plan, compilation)
                ? ManagedSelfMemberUse.Obstacle(
                    $"its body uses an accessor of '{symbol.Name}', " +
                    "which generated code outside the struct cannot reach")
                : ManagedSelfMemberUse.Direct;
        }

        if (!CanStub(symbol, plan, compilation))
        {
            return ManagedSelfMemberUse.Obstacle(Unreachable(symbol));
        }

        return IsStubbable(name, use, model)
            ? ManagedSelfMemberUse.Stub
            : ManagedSelfMemberUse.Obstacle(
                $"its body uses '{symbol.Name}' in a form that its copy cannot spell: an object initializer, a " +
                "null-conditional or pointer access, or a receiver that is not a variable");
    }

    /// <summary>
    /// Why the copy cannot write the creation or the element access <paramref name="node"/>, or <see langword="null"/>
    /// when it can: it runs a constructor or an indexer that generated code outside the struct cannot reach.
    /// </summary>
    public static string? FindUnreachableCall(SyntaxNode node, ManagedHolderPlan plan, SemanticModel model,
        Compilation compilation)
    {
        if (node is not (BaseObjectCreationExpressionSyntax or ElementAccessExpressionSyntax
                or ElementBindingExpressionSyntax) ||
            model.GetSymbolInfo(node).Symbol is not { } member ||
            plan.CanName(member, compilation))
        {
            return null;
        }

        var what = member is IMethodSymbol { MethodKind: MethodKind.Constructor } ? "a constructor" : "an indexer";
        return $"its body uses {what} of '{member.ContainingType?.Name}', " +
               "which generated code outside the struct cannot reach";
    }

    /// <summary>Whether the symbol is a field, a property, an event or a method of <paramref name="self"/>.</summary>
    public static bool IsMemberOf(ISymbol symbol, INamedTypeSymbol self) =>
        symbol is IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary } &&
        SymbolEqualityComparer.Default.Equals(symbol.ContainingType?.OriginalDefinition, self);

    private static string Unreachable(ISymbol symbol) =>
        $"its body names '{symbol.Name}', which generated code outside the struct cannot reach";

    // The members that a stub reaches: an instance field that is a variable of a nameable type, and an instance
    // auto-property of a nameable type. Nothing else has a stub
    private static bool CanStub(ISymbol symbol, ManagedHolderPlan plan, Compilation compilation) => symbol switch
    {
        IFieldSymbol { IsStatic: false, IsConst: false, RefKind: RefKind.None, IsFixedSizeBuffer: false } field =>
            ManagedMemberObstacles.CanNameType(field.Type, plan, compilation),
        IPropertySymbol { IsStatic: false, IsIndexer: false, RefKind: RefKind.None } property =>
            StructAbiMembers.IsAutoProperty(property) &&
            ManagedMemberObstacles.CanNameType(property.Type, plan, compilation),
        _ => false
    };

    // A property that the holder can name, whose accessor that the use needs it cannot: a store needs the setter (and
    // the getter too, for a compound store), a read the getter
    private static bool UsesInaccessibleAccessor(ISymbol symbol, ExpressionSyntax use, ManagedHolderPlan plan,
        Compilation compilation)
    {
        if (symbol is not IPropertySymbol property)
        {
            return false;
        }

        var writes = PropertyAccessorCall.IsAssignmentTarget(use);
        var reads = !writes || !IsPlainStore(use);
        return (writes && property.SetMethod is { } setter && !plan.CanName(setter, compilation)) ||
               (reads && property.GetMethod is { } getter && !plan.CanName(getter, compilation));
    }

    // <target> = <value> or a deconstruction, which store without reading the target (a compound assignment, ??= and a
    // step read it first)
    private static bool IsPlainStore(SyntaxNode use) =>
        PropertyAccessorCall.SkipTargetWrappers(use).Parent is AssignmentExpressionSyntax assignment &&
        assignment.IsKind(SyntaxKind.SimpleAssignmentExpression);

    // The stub takes the struct by 'in': the use is the name of a member read through the implicit this, or the member
    // of a simple member access whose receiver is a variable
    private static bool IsStubbable(SimpleNameSyntax name, ExpressionSyntax use, SemanticModel model) =>
        use == name
            ? ManagedMemberObstacles.IsImplicitSelfPosition(name)
            : use is MemberAccessExpressionSyntax access &&
              access.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
              model.GetSafeOperation(access.Expression).IsVariable();
}
