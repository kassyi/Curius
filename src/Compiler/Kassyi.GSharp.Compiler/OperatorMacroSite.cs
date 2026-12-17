namespace Kassyi.GSharp.Compiler;

/// <summary>
/// A place where an operator macro is expanded: the statement that holds it, the node that stands for it in reports and
/// in the search for a context variable, and what receives its result. The resolver, the checks of the analyzer, the
/// C++ emitter and the managed expansion all take the site, so a form of it (an assignment statement, a local
/// declaration) is known to one place.
/// </summary>
/// <param name="Statement">The statement that is replaced by the expansion.</param>
/// <param name="Node">
/// The node the expansion is reported at, and the position a context variable is searched from: the assignment, or the
/// declarator (which is not in scope within its own initializer).
/// </param>
/// <param name="Target">
/// The expression the result is assigned to (the left side of an assignment), or <see langword="null"/> for a
/// declaration, whose result is the local it declares.
/// </param>
/// <param name="DeclaredLocal">The local that a declaration declares, or <see langword="null"/> for an assignment.</param>
/// <param name="Value">The expression the operator macro is in: the right side of the assignment, or the initializer.</param>
internal readonly record struct OperatorMacroSite(
    StatementSyntax Statement,
    SyntaxNode Node,
    ExpressionSyntax? Target,
    ILocalSymbol? DeclaredLocal,
    ExpressionSyntax Value)
{
    /// <summary>
    /// The site of <paramref name="node"/>, an assignment or a declarator, or <see langword="null"/> when it is none of
    /// the forms that G# expands: an assignment that is not a statement of its own, a declarator without an initializer.
    /// </summary>
    public static OperatorMacroSite? Of(SyntaxNode node, SemanticModel semanticModel) => node switch
    {
        AssignmentExpressionSyntax assignment => FromAssignment(assignment),
        VariableDeclaratorSyntax declarator => FromDeclarator(declarator, semanticModel),
        _ => null
    };

    /// <summary>
    /// The site of <paramref name="assignment"/>, or <see langword="null"/> when it is not an expression statement.
    /// </summary>
    public static OperatorMacroSite? FromAssignment(AssignmentExpressionSyntax assignment) =>
        assignment.Parent is ExpressionStatementSyntax statement
            ? new OperatorMacroSite(statement, assignment, assignment.Left, null, assignment.Right)
            : null;

    /// <summary>
    /// The site of <paramref name="declarator"/>, or <see langword="null"/> when it is not the declarator of a local
    /// declaration statement or has no initializer. Whether an operator macro may be expanded there is decided by
    /// <see cref="OperatorMacroPosition"/>.
    /// </summary>
    public static OperatorMacroSite? FromDeclarator(VariableDeclaratorSyntax declarator, SemanticModel semanticModel) =>
        declarator is
        {
            Initializer.Value: { } value,
            Parent: VariableDeclarationSyntax { Parent: LocalDeclarationStatementSyntax statement }
        } &&
        semanticModel.GetDeclaredSymbol(declarator) is ILocalSymbol local
            ? new OperatorMacroSite(statement, declarator, null, local, value)
            : null;
}
