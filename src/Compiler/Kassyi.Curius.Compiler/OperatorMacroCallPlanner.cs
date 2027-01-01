using static Kassyi.Curius.Compiler.OperatorMacroContext;
using static Kassyi.Curius.Compiler.OperatorMacroResolver;

namespace Kassyi.Curius.Compiler;

/// <summary>
/// Decides how the target of a resolved operator macro (<see cref="OperatorMacroResolver.TryResolve"/>) is called:
/// its context variable, its arguments in parameter order (how each is passed, the type it converts to, whether it is
/// evaluated into a temporary first), what evaluating the operands reads and writes, and how a <c>&amp;&amp;</c> or
/// <c>||</c> over it is expanded. The C++ emitter
/// (<see cref="Transpiler.Rules.MacroRules.GpuOperatorMacroTranspiler"/>) and the managed expansion
/// (<see cref="Transpiler.ManagedOperatorMacroExpander"/>) write the same plan.
/// </summary>
internal static class OperatorMacroCallPlanner
{
    /// <summary>
    /// The call of the target of <paramref name="macro"/> with <paramref name="result"/> as its result
    /// (<see langword="null"/>: the temporary of an inner operator macro), or <paramref name="failure"/> (the message
    /// argument of CURI0003) when the context variable cannot be found.
    /// </summary>
    public static bool TryPrepareCall(ExpressionSyntax? result, OperatorMacro macro,
        SyntaxNode site, SemanticModel model, out MacroCall call, out string? failure)
    {
        call = default;
        failure = null;
        if (macro.TargetMethod is not { } target)
        {
            return false;
        }

        ISymbol? contextVariable = null;
        if (macro.HasContext && !TryFindContextVariable(site, target, model, out contextVariable, out failure))
        {
            return false;
        }

        // The result takes its parameter also when it is a temporary; each operand the operator has takes the next one
        var (left, right, extra) = OperatorMacroSyntax.ExtractOperands(macro.OperatorCall);
        var index = contextVariable != null ? 1 : 0;
        var resultOperand = new MacroOperand(result, target.Parameters[index++]);
        var leftOperand = MapOperand(left, target, ref index);
        var rightOperand = MapOperand(right, target, ref index);
        var extraOperand = MapOperand(extra, target, ref index);
        call = new MacroCall(target, contextVariable, resultOperand, leftOperand, rightOperand, extraOperand);
        return true;
    }

    // <operand> and the parameter at <index> (then the next one), or no parameter when the operator has no such operand
    private static MacroOperand MapOperand(ExpressionSyntax? operand, IMethodSymbol target, ref int index) =>
        operand != null ? new MacroOperand(operand, target.Parameters[index++]) : default;

    /// <summary>
    /// The arguments of <paramref name="call"/> in parameter order: the context, then the result and each operand the
    /// operator has. An operand up to <paramref name="lastSpilled"/> (<see cref="LastSequencedOperand"/>) whose
    /// evaluation has an effect (<paramref name="effects"/>, from <see cref="GetOperandEffects"/>;
    /// <see langword="null"/>: none spills) is evaluated into a temporary first, the result only when its location
    /// interferes with an operand; an operator macro among the operands is always computed into one.
    /// </summary>
    internal static ImmutableArray<MacroArgument> PlanArguments(in MacroCall call, OperatorMacro macro,
        ExpressionEffects[]? effects, int lastSpilled, SemanticModel model)
    {
        var arguments = ImmutableArray.CreateBuilder<MacroArgument>(MacroCall.OperandRoles.Length + 1);
        if (call.ContextVariable != null)
        {
            arguments.Add(new MacroArgument(MacroArgumentKind.Context, call.Target.Parameters[0],
                MacroOperandRole.Context, null, null, null, spills: false));
        }

        foreach (var role in MacroCall.OperandRoles)
        {
            if (call.GetOperand(role) is not { Parameter: { } parameter } operand)
            {
                continue;
            }

            var index = (int)role;
            var spills = effects != null && index <= lastSpilled && !effects[index].IsEmpty &&
                         (role != MacroOperandRole.Result || MustFindTargetFirst(effects));
            arguments.Add(PlanOperand(operand.Expression, parameter, role, macro, spills, model));
        }

        return arguments.ToImmutable();
    }

    // The argument of the operand in <role>: the temporary of the inner operator macro this call computes (no operand),
    // an inner operator macro, or the operand itself
    private static MacroArgument PlanOperand(ExpressionSyntax? operand, IParameterSymbol parameter,
        MacroOperandRole role, OperatorMacro macro, bool spills, SemanticModel model)
    {
        if (operand is null)
        {
            return new MacroArgument(MacroArgumentKind.InnerResult, parameter, role, null, null, null, spills: false);
        }

        if (macro.FindNested(operand) is { Inner.ResultType: not null } nested)
        {
            return new MacroArgument(MacroArgumentKind.NestedOperand, parameter, role, operand, nested, null,
                spills: false);
        }

        return new MacroArgument(MacroArgumentKind.Operand, parameter, role, operand, null,
            model.GetTypeSymbol(operand), spills);
    }

    /// <summary>
    /// The last operand of <paramref name="call"/> that must be evaluated before the call, by its
    /// <see cref="MacroOperandRole"/>, or -1: two operands interfere or each run a check
    /// (<see cref="OperandEvaluationOrder.LastSequencedOperand"/>), or one writes or checks and the call names an array
    /// element as its result, which C# checks when it stores the value, after every operand.
    /// </summary>
    internal static int LastSequencedOperand(in MacroCall call, ReadOnlySpan<ExpressionEffects> effects,
        SemanticModel model)
    {
        return Math.Max(OperandEvaluationOrder.LastSequencedOperand(effects),
            LastOperandBeforeStoreCheck(call, effects, model));
    }

    /// <summary>
    /// The last operand of <paramref name="call"/> that must be evaluated before the call because the call names an
    /// array element as its result, or -1: C# checks the element when it stores the value, after an operand that checks
    /// or writes (<paramref name="effects"/>, from <see cref="GetOperandEffects"/>).
    /// </summary>
    internal static int LastOperandBeforeStoreCheck(in MacroCall call, ReadOnlySpan<ExpressionEffects> effects,
        SemanticModel model)
    {
        if (call.Result is not { Expression: { } result, Parameter: { } parameter } || !StoresResult(parameter) ||
            !ExpressionEffects.OfLocation(result, model).EmitsCheck)
        {
            return -1;
        }

        for (var i = effects.Length - 1; i > (int)MacroOperandRole.Result; i--)
        {
            if (RunsBeforeStoreCheck(effects[i]))
            {
                return i;
            }
        }

        return -1;
    }

    // Whether the check of the element that receives the result shows when it runs before <operand>
    private static bool RunsBeforeStoreCheck(in ExpressionEffects operand) =>
        operand.EmitsCheck || operand.Writes.KeepsPlace;

    // Whether finding the location of the result, which C# does first, interferes with an operand or runs a check as an
    // operand does
    private static bool MustFindTargetFirst(ReadOnlySpan<ExpressionEffects> effects)
    {
        var target = effects[(int)MacroOperandRole.Result];
        foreach (ref readonly var operand in effects.Slice((int)MacroOperandRole.Left))
        {
            if (target.InterferesWith(operand) || target.CheckInterferesWith(operand))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What evaluating each operand of <paramref name="call"/> reads and writes, indexed by its
    /// <see cref="MacroOperandRole"/> (the C# order: result, left, right, extra): a result stored through
    /// <see langword="ref"/> or <see langword="out"/> (<see cref="StoresResult"/>) as the target of an assignment,
    /// an operator macro among them as its operands and calls, an operand passed as its storage
    /// (<see cref="IsPassedAsLocation"/>) as its location, any other as its value.
    /// </summary>
    internal static ExpressionEffects[] GetOperandEffects(in MacroCall call, OperatorMacro macro,
        SyntaxNode site, SemanticModel model)
    {
        var effects = new ExpressionEffects[MacroCall.OperandRoles.Length];
        foreach (var role in MacroCall.OperandRoles)
        {
            if (call.GetOperand(role) is not { Expression: { } operand, Parameter: { } parameter })
            {
                continue;
            }

            effects[(int)role] = role == MacroOperandRole.Result && StoresResult(parameter)
                ? ExpressionEffects.OfAssignmentTarget(operand, model)
                : macro.TryGetNested(operand, out var inner) ? GetNestedEffects(inner, site, model)
                : IsPassedAsLocation(operand, parameter, role, model) ? ExpressionEffects.OfLocation(operand, model)
                : ExpressionEffects.Of(operand, model);
        }

        return effects;
    }

    /// <summary>
    /// How a <c>&amp;&amp;</c> or <c>||</c> over an operator macro (<paramref name="macro"/>, with its
    /// <see cref="OperatorMacro.Test"/>) is expanded: <c>x &amp;&amp; y</c> is <c>T.false(x) ? x : T.&amp;(x, y)</c>
    /// and <c>x || y</c> is <c>T.true(x) ? x : T.|(x, y)</c> (C# spec §12.14.3), so the left operand is evaluated once
    /// into a temporary, tested, and either assigned to the result or passed to the target, whose call (with the right
    /// operand) runs only when the test fails.
    /// </summary>
    /// <remarks>
    /// C# evaluates the target of the assignment before the left operand. The target is evaluated into a reference
    /// first when it interferes with an operand (<paramref name="effects"/>, from <see cref="GetOperandEffects"/>) or
    /// both run a check: the left one is evaluated before the target is used, and C++ leaves the order of the call's
    /// arguments open. For the same reason the right operand is evaluated before the call when the target is an array
    /// element, which C# checks when it stores the value.
    /// </remarks>
    internal static MacroConditionalPlan PlanConditional(in MacroCall call, OperatorMacro macro,
        ExpressionEffects[] effects, SemanticModel model)
    {
        var test = macro.Test ?? throw new InvalidOperationException("The operator macro is not a && or ||.");
        var target = effects[(int)MacroOperandRole.Result];
        // operator true / false runs before the target is used too
        var spillsTarget = call.Result.Expression != null && !target.IsEmpty &&
                           (MustFindTargetFirst(effects) ||
                            target.InterferesWith(ExpressionEffects.OfCall(test, null, model)));
        var spillsRight = LastOperandBeforeStoreCheck(call, effects, model) >= (int)MacroOperandRole.Right;
        return new MacroConditionalPlan(test, IsPassedByReference(test.Parameters[0]), spillsTarget, spillsRight);
    }

    // What computing <inner> reads and writes: its operands, and the calls of its target and of the operator macros
    // nested in it (ExpressionEffects.OfCall, with the context variable passed by reference)
    private static ExpressionEffects GetNestedEffects(OperatorMacro inner, SyntaxNode site,
        SemanticModel model) =>
        AddCallEffects(inner, site, model, ExpressionEffects.Of(inner.OperatorCall, model));

    private static ExpressionEffects AddCallEffects(OperatorMacro macro, SyntaxNode site,
        SemanticModel model, ExpressionEffects effects)
    {
        if (macro.TargetMethod is { } target)
        {
            ISymbol? contextVariable = null;
            if (macro.HasContext)
            {
                TryFindContextVariable(site, target, model, out contextVariable, out _);
            }

            effects = effects.Union(ExpressionEffects.OfCall(target, contextVariable, model));
        }

        if (macro.Test is { } test)
        {
            effects = effects.Union(ExpressionEffects.OfCall(test, null, model));
        }

        if (macro.Nested.IsDefaultOrEmpty)
        {
            return effects;
        }

        foreach (var nested in macro.Nested)
        {
            effects = AddCallEffects(nested.Inner, site, model, effects);
        }

        return effects;
    }

    /// <summary>
    /// Whether the target receives the storage that <paramref name="operand"/> names, and not a copy of its value: the
    /// target of the assignment, or an operand that is storage, passed to a parameter by reference.
    /// </summary>
    internal static bool IsPassedAsLocation(ExpressionSyntax operand, IParameterSymbol parameter,
        MacroOperandRole role, SemanticModel model) =>
        IsPassedByReference(parameter) &&
        (role == MacroOperandRole.Result || RefSyntaxHelper.IsOperatorOperandLocation(operand, model));

    /// <summary>
    /// Whether the target stores the result into the assignment target through <paramref name="parameter"/>, a
    /// <see langword="ref"/> or <see langword="out"/> result parameter. A result passed by value (a handle that the
    /// target writes through) or as <see langword="in"/> is an argument the call reads, in the C# order of the
    /// arguments, and nothing is stored into the assignment target.
    /// </summary>
    internal static bool StoresResult(IParameterSymbol parameter) =>
        parameter.RefKind is RefKind.Ref or RefKind.Out;

    internal static bool IsPassedByReference(IParameterSymbol parameter) =>
        parameter.RefKind is RefKind.Ref or RefKind.Out or RefKind.In or RefKind.RefReadOnlyParameter;
}
