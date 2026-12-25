namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>How a body runs a member (<see cref="ManagedMemberUse"/>), which decides how a managed copy can call the member's copy.</summary>
internal enum ManagedMemberUseKind
{
    /// <summary>
    /// The member runs without a name that a copy could write anew: a constructor, a conversion, an operator, an
    /// indexer, the members of a <c>foreach</c>, a <c>Deconstruct</c>, the <c>Add</c> of a collection initializer. Every
    /// form that is not listed below is one of these.
    /// </summary>
    Other,

    /// <summary>
    /// The member of a type argument whose type arguments grow without end, as those of
    /// <c>struct W&lt;T&gt; : I&lt;W&lt;W&lt;T&gt;&gt;&gt;</c>.
    /// What such a member runs is not searched, and .NET cannot load the type, so the managed path does not run it.
    /// </summary>
    Endless,

    /// <summary>
    /// A call or a method group of a device function, which names it (<see cref="ManagedRouting"/>), or the target of an
    /// operator macro, which the managed body calls by its name (<see cref="ManagedOperatorMacroExpander"/>).
    /// </summary>
    Call,

    /// <summary>The <c>Dispose</c> that a <c>using</c> calls.</summary>
    Using,

    /// <summary>The <c>CompareTo</c> or <c>Compare</c> that a <c>MemoryExtensions.Sort</c> calls.</summary>
    Sort,

    /// <summary>An accessor of a property that the body names.</summary>
    Property
}

/// <summary>A member that a body runs, and the syntax that runs it.</summary>
/// <param name="Member">The method or accessor as the body constructs it.</param>
/// <param name="Kind">How the body runs it.</param>
/// <param name="Site">The syntax node of the call, name or statement that runs it.</param>
internal readonly record struct ManagedMemberUse(IMethodSymbol Member, ManagedMemberUseKind Kind, SyntaxNode Site)
{
    /// <summary>The definition of <see cref="Member"/>.</summary>
    public IMethodSymbol Definition => ManagedVersionAnalysis.GetDefinition(Member);
}

/// <summary>Why the managed path runs a member as the user wrote it although it needs a copy, for CURI0138.</summary>
/// <param name="Reason">Why there is no copy, as the end of a sentence.</param>
/// <param name="Advice">What the user can do about it, as a sentence.</param>
internal readonly record struct ManagedMemberObstacle(string Reason, string Advice);

/// <summary>A member that a body runs as the user wrote it although it needs a copy.</summary>
/// <param name="Site">The syntax of the body that runs the member, directly or through a copied member.</param>
/// <param name="Member">The member without a copy.</param>
/// <param name="Obstacle">Why it has none.</param>
internal readonly record struct ManagedMemberBlock(SyntaxNode Site, IMethodSymbol Member, ManagedMemberObstacle Obstacle);
