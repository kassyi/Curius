namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>A section of the switch of a state machine that is being built.</summary>
internal sealed class StateSection(int state, LabeledStatementSyntax? label, List<StatementSyntax> statements)
{
    /// <summary>The state of the section.</summary>
    public int State { get; } = state;

    /// <summary>The label in front of its block, or <see langword="null"/>.</summary>
    public LabeledStatementSyntax? Label { get; } = label;

    /// <summary>The statements of its block.</summary>
    public List<StatementSyntax> Statements { get; } = statements;

    /// <summary>The variables of a <c>using</c> that are open where the state starts, outermost first.</summary>
    public ImmutableArray<ExpressionSyntax> Open { get; set; } = [];
}
