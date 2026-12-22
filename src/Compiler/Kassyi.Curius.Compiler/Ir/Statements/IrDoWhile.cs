namespace Kassyi.Curius.Compiler.Ir.Statements;

/// <summary>A <see langword="do"/> loop: the condition is evaluated after every iteration.</summary>
/// <param name="body">The statement repeated.</param>
/// <param name="condition">The condition, a <see cref="bool"/> value.</param>
/// <param name="conditionLocals">The locals declared in the condition (<c>out var x</c>).</param>
/// <param name="continueLabel">Where a <see langword="continue"/> of the loop goes: the condition.</param>
/// <param name="exitLabel">Where a <see langword="break"/> of the loop goes.</param>
/// <param name="source">Where the node comes from.</param>
internal sealed class IrDoWhile(IrStatement body, IrExpression condition, ImmutableArray<IrVariable> conditionLocals,
    IrLabel continueLabel, IrLabel exitLabel, IrSource source) : IrLoop(body, continueLabel, exitLabel, source)
{
    /// <summary>The condition evaluated after each iteration.</summary>
    public IrExpression Condition { get; } = condition;

    /// <summary>The locals declared in the condition (<c>out var x</c>).</summary>
    public ImmutableArray<IrVariable> ConditionLocals { get; } = conditionLocals;

    /// <summary>This node with the given children; this node itself when they are the same.</summary>
    public IrDoWhile Update(IrStatement body, IrExpression condition) =>
        body == Body && condition == Condition
            ? this
            : KeepSpelling(new IrDoWhile(body, condition, ConditionLocals, ContinueLabel, ExitLabel, Source));
}
