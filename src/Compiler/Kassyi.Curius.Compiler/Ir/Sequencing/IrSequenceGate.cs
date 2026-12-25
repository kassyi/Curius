namespace Kassyi.Curius.Compiler.Ir.Sequencing;

/// <summary>
/// Whether two operands keep the C# order through temporaries, by the rule the syntax path uses
/// (<see cref="OperandEvaluationOrder.LastSequencedOperand"/>); the IR has no copy of the rule.
/// </summary>
internal static class IrSequenceGate
{
    /// <summary>
    /// Whether <paramref name="first"/> and the later <paramref name="second"/> must be evaluated into temporaries: they
    /// interfere, or each runs a check the emitted C++ writes (<see cref="OperandEvaluationOrder.LastSequencedOperand"/>).
    /// </summary>
    public static bool MustSequence(ExpressionEffects first, ExpressionEffects second) =>
        OperandEvaluationOrder.LastSequencedOperand([first, second]) >= 0;
}
