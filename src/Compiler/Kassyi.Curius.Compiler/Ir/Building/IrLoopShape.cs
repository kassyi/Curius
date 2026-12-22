using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Ir.Building;

/// <summary>
/// The loops the builder builds as nodes, one predicate shared by the label pre-pass, the builder and the walk of
/// <see cref="IrJumpScopes"/>: every other loop stays opaque.
/// </summary>
internal static class IrLoopShape
{
    /// <summary>Whether the builder builds <paramref name="loop"/> as a node.</summary>
    public static bool IsBuilt(ILoopOperation loop, Compilation compilation) => loop switch
    {
        IWhileLoopOperation @while => IsWhile(@while) || IsDoWhile(@while),
        IForLoopOperation @for => IsFor(@for, compilation),
        IForEachLoopOperation forEach => IrForEachShape.TryOf(forEach, compilation, out _, out _, out _),
        _ => false
    };

    /// <summary>A <see langword="while"/> loop: the condition tested before the body.</summary>
    public static bool IsWhile(IWhileLoopOperation loop) =>
        loop is { ConditionIsTop: true, ConditionIsUntil: false, Condition: not null };

    /// <summary>A <see langword="do"/> loop: the condition tested after the body.</summary>
    public static bool IsDoWhile(IWhileLoopOperation loop) =>
        loop is { ConditionIsTop: false, ConditionIsUntil: false, Condition: not null };

    /// <summary>
    /// A <see langword="for"/> loop whose initializers are all declarations or all expression statements, whose
    /// condition declares only its condition locals, and whose incrementors are expression statements declaring no
    /// local.
    /// </summary>
    public static bool IsFor(IForLoopOperation loop, Compilation compilation) =>
        (loop.Before.IsEmpty ||
         loop.Before
             .AsStackEnumerable()
             .All(static operation => operation is IVariableDeclarationGroupOperation) ||
         loop.Before
             .AsStackEnumerable()
             .All(static operation => operation is IExpressionStatementOperation)) &&
        (loop.Condition is null || IrDeclaredLocals.AllIn(loop.Condition.Syntax, loop.ConditionLocals, compilation)) &&
        TryIncrementors(loop, out _);

    /// <summary>
    /// The incrementors of <paramref name="loop"/>: expression statements that declare no local. Roslyn lists them
    /// directly, or in one block when they declare a local (such a block has locals and is refused).
    /// </summary>
    public static bool TryIncrementors(IForLoopOperation loop, out ImmutableArray<IOperation> incrementors)
    {
        var operations = loop.AtLoopBottom is [IBlockOperation { Locals.IsEmpty: true } block]
            ? block.Operations
            : loop.AtLoopBottom;
        incrementors = ImmutableArray<IOperation>.Empty;
        if (!operations
                .AsStackEnumerable()
                .All(static operation => operation is IExpressionStatementOperation expression &&
                                         !IrDeclaredLocals.DeclaresAny(expression.Syntax)))
        {
            return false;
        }

        incrementors = operations;
        return true;
    }
}
