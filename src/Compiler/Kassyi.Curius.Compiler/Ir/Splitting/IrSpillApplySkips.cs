using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Compiler.Ir.Splitting;

/// <summary>
/// Decides whether <see cref="IrSpillRewriter"/> rewrites a planned statement or leaves it to the syntax-based
/// lowering (<see cref="IrSpillApplySkip"/>), before anything is rewritten.
/// </summary>
internal static class IrSpillApplySkips
{
    /// <summary>
    /// Whether to skip <paramref name="plan"/> (<see cref="IrSpillApplySkip.LoopCondition"/> for the header of a
    /// loop; otherwise the first reason in the order of the steps); none when it is rewritten.
    /// </summary>
    public static IrSpillApplySkip Of(IrStatementSpillPlan plan) =>
        plan.Statement is IrLoop ? IrSpillApplySkip.LoopCondition : OfSteps(plan);

    /// <summary>
    /// Whether to skip the steps of <paramref name="plan"/> in their order without treating a <see langword="while"/>
    /// loop condition as a skip.
    /// </summary>
    public static IrSpillApplySkip OfSteps(IrStatementSpillPlan plan)
    {
        var receivers = ExtensionReceiversOfSplits(plan.Statement);
        return Of(plan.Steps, receivers);
    }

    private static IrSpillApplySkip Of(ImmutableArray<IrSpillStep> steps, IrExpression[] receivers)
    {
        foreach (var step in steps)
        {
            var skip = step switch
            {
                IrSpillConditional { Node: IrCoalesce } => IrSpillApplySkip.CoalesceHoldsSplit,
                IrSpillConditional conditional => OfBranches(conditional, receivers),
                IrSpillValue { Node: IrConversion { IsImplicit: true, Conversion.Method: not null } } =>
                    IrSpillApplySkip.UserDefinedImplicitConversionSpill,
                IrSpillValue { Node: IrConversion { IsImplicit: true } conversion }
                    when !IrStayInPlace.IsInsertedWithoutEffect(conversion) =>
                    IrSpillApplySkip.InsertedExplicitConversionSpill,
                IrSpillValue { Role: IrSpillRole.SplitReceiver } or IrSpillCheck
                    when IsBelowAny(step.Node, receivers) => IrSpillApplySkip.SplitExtensionReceiver,
                _ when HasNoSyntax(step.Node) => IrSpillApplySkip.SynthesizedOperand,
                _ => IrSpillApplySkip.None
            };
            if (skip != IrSpillApplySkip.None)
            {
                return skip;
            }
        }

        return IrSpillApplySkip.None;
    }

    private static IrSpillApplySkip OfBranches(IrSpillConditional conditional, IrExpression[] receivers)
    {
        foreach (var branch in conditional.Branches)
        {
            var skip = Of(branch, receivers);
            if (skip != IrSpillApplySkip.None)
            {
                return skip;
            }
        }

        return IrSpillApplySkip.None;
    }

    // The receivers of the extension methods that split and are called on them (x.M())
    private static IrExpression[] ExtensionReceiversOfSplits(IrStatement statement) =>
        IrNodeChildren.DescendantsAndSelf(statement)
            .AsStackEnumerable()
            .OfType<IrCall>()
            .Where(static call => call.Classification is { IsClassified: true, Split.IsSplit: true })
            .SelectMany(static call => call.Arguments
                .AsStackEnumerable()
                .Where(static argument => argument.Kind == IrArgumentKind.ExtensionReceiver)
                .Select(static argument => argument.Value)
            ).ToArray();

    // [WHY] An implicit conversion without an operator has the syntax of its operand, and the emitter writes it from
    // the context; any other node made for no syntax (a default argument, a params array) has none to copy
    private static bool HasNoSyntax(IrExpression node) =>
        node.Source.Synthesized && node is not IrConversion { IsImplicit: true, Conversion.Method: null };

    private static bool IsBelowAny(IrExpression node, IrExpression[] receivers) =>
        receivers
            .AsStackEnumerable()
            .Any(node, static (receiver, target) => IrNodeChildren.Exists(receiver, child => child == target));
}
