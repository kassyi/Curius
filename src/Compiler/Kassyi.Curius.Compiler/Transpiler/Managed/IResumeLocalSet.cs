namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The locals that a state machine declares again on every resume (<see cref="ResumeLocals"/>), as
/// <see cref="ContextLocalRewriter"/> looks them up: the native and the managed state machines keep different details of
/// them.
/// </summary>
internal interface IResumeLocalSet
{
    /// <summary>Whether the declaration <paramref name="key"/> is a resume local.</summary>
    bool Contains(DeclarationKey key);

    /// <summary>
    /// Whether <see cref="CreateInitialization"/> replaces the initialization of <paramref name="key"/>: a resume local, or
    /// a field of the frame whose <c>stackalloc</c> block the frame holds.
    /// </summary>
    bool ReplacesInitialization(DeclarationKey key);

    /// <summary>
    /// The statement that replaces the initialization of the resume local <paramref name="key"/> where it is declared,
    /// given the reference to the local and the rewritten initializer (<see cref="ResumeLocals.CreateInitialization"/>);
    /// <see langword="null"/> removes the initialization.
    /// </summary>
    StatementSyntax? CreateInitialization(DeclarationKey key, ExpressionSyntax name, ExpressionSyntax value);
}
