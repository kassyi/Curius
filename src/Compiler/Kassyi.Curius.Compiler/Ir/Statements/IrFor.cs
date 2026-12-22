namespace Kassyi.Curius.Compiler.Ir.Statements;

/// <summary>
/// A <see langword="for"/> loop: the initializers once, then the condition, the body and the incrementors in every
/// iteration.
/// </summary>
/// <param name="before">
/// The initializers: empty, all <see cref="IrLocalDeclaration"/> (one per declared local), or all
/// <see cref="IrExpressionStatement"/>.
/// </param>
/// <param name="condition">
/// The condition, a <see cref="bool"/> value; <see langword="null"/> for <c>for (;;)</c>.
/// </param>
/// <param name="incrementors">The incrementors, expressions evaluated after the body in their order.</param>
/// <param name="body">The statement repeated.</param>
/// <param name="locals">The locals the initializers declare, whose scope is the whole loop.</param>
/// <param name="conditionLocals">
/// The locals the condition declares, whose scope is the condition, the body and the incrementors of one iteration.
/// </param>
/// <param name="continueLabel">Where a <see langword="continue"/> of the loop goes: the incrementors.</param>
/// <param name="exitLabel">Where a <see langword="break"/> of the loop goes.</param>
/// <param name="source">Where the node comes from.</param>
internal sealed class IrFor(ImmutableArray<IrStatement> before, IrExpression? condition,
    ImmutableArray<IrExpression> incrementors, IrStatement body, ImmutableArray<IrVariable> locals,
    ImmutableArray<IrVariable> conditionLocals, IrLabel continueLabel, IrLabel exitLabel, IrSource source)
    : IrLoop(body, continueLabel, exitLabel, source)
{
    /// <summary>The initializers.</summary>
    public ImmutableArray<IrStatement> Before { get; } = before;

    /// <summary>The condition; <see langword="null"/> for <c>for (;;)</c>.</summary>
    public IrExpression? Condition { get; } = condition;

    /// <summary>The incrementors, evaluated after the body in their order.</summary>
    public ImmutableArray<IrExpression> Incrementors { get; } = incrementors;

    /// <summary>The locals the initializers declare, whose scope is the whole loop.</summary>
    public ImmutableArray<IrVariable> Locals { get; } = locals;

    /// <summary>The locals the condition declares, whose scope is one iteration.</summary>
    public ImmutableArray<IrVariable> ConditionLocals { get; } = conditionLocals;

    /// <summary>This node with the given children; this node itself when they are the same.</summary>
    public IrFor Update(ImmutableArray<IrStatement> before, IrExpression? condition,
        ImmutableArray<IrExpression> incrementors, IrStatement body) =>
        before == Before && condition == Condition && incrementors == Incrementors && body == Body
            ? this
            : KeepSpelling(new IrFor(before, condition, incrementors, body, Locals, ConditionLocals, ContinueLabel,
                ExitLabel, Source));
}
