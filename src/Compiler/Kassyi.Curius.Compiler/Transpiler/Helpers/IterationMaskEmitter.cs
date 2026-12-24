namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the CUDA text of the hidden iteration mask: the last parameter of a device function, local function or direct
/// lambda that reaches <c>Warp.ActiveMask()</c>, the argument of a call to one, and <c>Warp.ActiveMask()</c> narrowed to
/// the lanes of the iteration (<see cref="IterationMaskExpression"/>).
/// </summary>
/// <remarks>
/// The decisions are made in <see cref="IterationMaskParameters"/> and <see cref="ActiveMaskIterationPlanner"/>; this
/// class only writes. A call that no loop keys passes <c>0u</c>, which the callee reads as "no iteration to tell apart": a
/// set of lanes that made a call together in one iteration holds the calling lane, so it is never 0, and 0 differs from
/// the set of every lane that the first iteration of a loop passes.
/// </remarks>
internal static class IterationMaskEmitter
{
    // The argument of a call that sits outside any keyed loop of a kernel: no iteration to tell apart
    private const string NoIteration = "0u";

    /// <summary>
    /// Whether <paramref name="method"/> takes the hidden iteration mask for the dialect of <paramref name="context"/>.
    /// </summary>
    public static bool Takes(IMethodSymbol method, ref TranspileContext context) =>
        IterationMaskParameters.Takes(method, context.Emitter.Dialect, context.Query.SemanticModel.Compilation);

    /// <summary>
    /// Whether <paramref name="lambda"/> takes the hidden iteration mask for the dialect of <paramref name="context"/>.
    /// </summary>
    public static bool Takes(AnonymousFunctionExpressionSyntax lambda, ref TranspileContext context) =>
        IterationMaskParameters.TakesLambda(lambda, context.Query.SemanticModel, context.Emitter.Dialect);

    /// <summary>
    /// Appends <c>unsigned int __curius_iteration_mask</c>, the hidden last parameter, after a comma when
    /// <paramref name="hasPrecedingParameters"/>.
    /// </summary>
    public static void AppendParameter(bool hasPrecedingParameters, ref TranspileContext context)
    {
        context.Emitter.Writer.AppendIf(hasPrecedingParameters, ", ");
        context.Emitter.Writer.Append($"unsigned int {CuriusInternalNames.Lowering.IterationMask}");
    }

    /// <summary>
    /// Appends the parameter list of a local function that takes the iteration mask: its parameters, then
    /// <c>unsigned int __curius_iteration_mask</c>.
    /// </summary>
    public static void AppendParameterList(ParameterListSyntax parameters, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Parentheses())
        {
            for (var i = 0; i < parameters.Parameters.Count; i++)
            {
                context.Emitter.Writer.AppendIf(i > 0, ", ");
                context.Visitor.Visit(parameters.Parameters[i]);
            }

            AppendParameter(parameters.Parameters.Count > 0, ref context);
        }
    }

    /// <summary>
    /// Appends the last argument of <paramref name="call"/>, a call to <paramref name="callee"/>, when what it calls takes
    /// the iteration mask, after a comma when <paramref name="hasPrecedingOperands"/>.
    /// </summary>
    public static void AppendArgument(InvocationExpressionSyntax call, IMethodSymbol callee,
        bool hasPrecedingOperands, ref TranspileContext context)
    {
        if (!IterationMaskParameters.TakesAtCall(call, callee, context.Query.SemanticModel, context.Emitter.Dialect))
        {
            return;
        }

        var expression = IterationMaskExpression.For(call, context.Emitter.ActiveMaskIterations,
            context.Emitter.IterationMaskInScope, context.Emitter.ActiveMaskPrefixKeys);
        context.Emitter.Writer.AppendIf(hasPrecedingOperands, ",");
        if (expression.PassesOwnMaskUnchanged)
        {
            context.Emitter.Writer.Append(expression.UsesOwnMask ? CuriusInternalNames.Lowering.IterationMask : NoIteration);
            return;
        }

        // The set holds the calling lane, so it is never 0; the compiler need not test it in an inlined callee
        context.Emitter.Writer.Append($"{CuriusInternalNames.Prelude.IterationSet}(");
        AppendLanes(in expression, ref context);
        context.Emitter.Writer.Append(')');
    }

    /// <summary>
    /// Appends <c>Warp.ActiveMask()</c> as the text of <paramref name="expression"/>: the lanes that are active together
    /// and in the same iteration of the loops that hold the call, and that were passed the same iteration mask as the
    /// calling lane by the caller of the function.
    /// </summary>
    public static void AppendActiveMask(in IterationMaskExpression expression, ref TranspileContext context) =>
        AppendLanes(in expression, ref context);

    // [__curius_same_iteration(]<keys around __activemask()>[,__curius_iteration_mask)]
    private static void AppendLanes(in IterationMaskExpression expression, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.AppendIf(expression.UsesOwnMask, $"{CuriusInternalNames.Prelude.SameIteration}(");
        AppendKeyed(expression.Keys, expression.Keys.Length - 1, ref context);
        writer.AppendIf(expression.UsesOwnMask, $",{CuriusInternalNames.Lowering.IterationMask})");
    }

    private static void AppendKeyed(ImmutableArray<IterationKey> keys, int index, ref TranspileContext context)
    {
        if (index < 0)
        {
            context.Emitter.Writer.Append("__activemask()");
            return;
        }

        context.Emitter.Writer.Append("__match_any_sync");
        using (context.Emitter.Writer.Parentheses())
        {
            AppendKeyed(keys, index - 1, ref context);
            context.Emitter.Writer.Append(',');
            AppendKey(keys[index], ref context);
        }
    }

    private static void AppendKey(IterationKey key, ref TranspileContext context)
    {
        if (key.Kind == IterationKeyKind.LoopVariable && key.LoopVariable is { } loopVariable)
        {
            context.Emitter.Writer.Append("(unsigned int)");
            CppNameResolver.AppendSymbolName(loopVariable, ref context);
            return;
        }

        context.Emitter.Writer.Append($"{CuriusInternalNames.Lowering.IterationCounterPrefix}{key.CounterIndex}");
    }
}
