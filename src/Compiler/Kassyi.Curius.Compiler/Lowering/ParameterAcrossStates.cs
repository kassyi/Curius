using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Finds the parameters that the CPU state machine receives again on every resume and that a state reads after an
/// earlier state changed them, on the lowered state machine itself: a by-reference parameter bound to another variable
/// (<c>x = ref y</c>) and a changed by-value parameter of a <c>ref struct</c> type
/// (<see cref="LivenessRecorder.IsTrackedParameter"/>).
/// </summary>
/// <remarks>
/// <para>
/// [WHY] The change lasts only inside one call of the state function, through <c>goto case</c>. Lowering evaluates the
/// operands in front of a suspending call in an earlier state (<c>arr[(x = ref y).I] = Suspend() + x.I</c> binds
/// <c>x</c> before the call) and adds splits of its own (<c>Warp.ActiveMask()</c>), which the flow graph of the
/// analyzer does not show; the lowered body has all of them. <see cref="SpanAcrossStates"/> does the same for span
/// locals.
/// </para>
/// <para>
/// A parameter is found when a change of it reaches a split (<c>__curius_state = n; return;</c>) in the same call and
/// some path from state <c>n</c>, also through later resumes, reads it before replacing it
/// (<see cref="ParameterStateFlow"/>). Paths meet where the statements of the state meet, so a parameter that every
/// branch replaces is not found, nor is one that is changed only in a branch that returns. The fields of a parameter
/// are followed one by one: a change of <c>c.Y</c> does not lose <c>c.X</c> (<see cref="ParameterParts"/>).
/// </para>
/// <para>
/// The frame keeps the values of a by-value parameter (<see cref="KeptParameters"/>), so only a change of a part that
/// every resume passes again is lost: a span inside the parameter, a <c>ref</c> field, a field out of reach.
/// </para>
/// </remarks>
internal static class ParameterAcrossStates
{
    /// <summary>
    /// The parameters of <paramref name="method"/> whose change <paramref name="lowered"/> loses at a split, without
    /// the ones that the analyzer reports as CURI0039.
    /// </summary>
    /// <param name="lowered">The lowered state machine.</param>
    /// <param name="semanticModel">The semantic model of the tree that declares <paramref name="method"/>.</param>
    /// <param name="method">The kernel or device function, or <see langword="null"/> when it is not known.</param>
    public static ImmutableArray<ParameterSyntax> Find(
        LoweredStateMachine lowered,
        SemanticModel? semanticModel,
        MethodDeclarationSyntax? method)
    {
        if (semanticModel is null || method is null ||
            semanticModel.GetDeclaredSymbol<IMethodSymbol>(method) is not { } symbol ||
            lowered.LoweredBody.Statements.LastOrDefault() is not SwitchStatementSyntax body)
        {
            return ImmutableArray<ParameterSyntax>.Empty;
        }

        var tracked = ImmutableArray.CreateBuilder<IParameterSymbol>();
        symbol.Parameters
            .AsStackEnumerable()
            .Where(LivenessRecorder.IsTrackedParameter)
            .Where((lowered.KeptParameters, semanticModel.Compilation), static (parameter, s) =>
                !IsKeptWithEveryChange(parameter, s.KeptParameters, s.Compilation)
            ).AddTo(tracked);
        if (tracked.Count == 0)
        {
            return ImmutableArray<ParameterSyntax>.Empty;
        }

        var lost = new ParameterStateFlow(tracked.ToImmutable(), lowered.KeptParameters, body, semanticModel)
            .FindLostChanges();
        return lost.Count == 0
            ? ImmutableArray<ParameterSyntax>.Empty
            : RemoveReportedByAnalyzer(lost, semanticModel, method);
    }

    private static bool IsKeptWithEveryChange(
        IParameterSymbol parameter, ImmutableArray<KeptParameter> keptParameters, Compilation compilation) =>
        keptParameters
            .AsStackEnumerable()
            .Any(parameter, static (kept, p) => kept.Parameter.Ordinal == p.Ordinal) &&
        KeptParameters.KeepsChanges(parameter, compilation);

    private static ImmutableArray<ParameterSyntax> RemoveReportedByAnalyzer(
        ImmutableArray<ISymbol>.Builder lost, SemanticModel semanticModel, MethodDeclarationSyntax method)
    {
        var reported = method.SyntaxTree == semanticModel.SyntaxTree &&
                       new MethodFlowGraph(semanticModel, method).TryGetLiveness(out var graph, out var liveness)
            ? CrossBarrierLiveness.FindLiveAcrossSplit(graph, liveness, lost)
            : new bool[lost.Count];
        var remaining = ImmutableArray.CreateBuilder<ParameterSyntax>(lost.Count);
        for (var i = 0; i < reported.Length; i++)
        {
            if (!reported[i] && lost[i].DeclaringSyntaxReferences is [var reference, ..] &&
                reference.GetSyntax() is ParameterSyntax declaration)
            {
                remaining.Add(declaration);
            }
        }

        return remaining.ToImmutable();
    }
}
