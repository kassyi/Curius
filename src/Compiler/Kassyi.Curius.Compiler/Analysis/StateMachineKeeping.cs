#pragma warning disable SA1402 // The stage is the vocabulary of the question beside it

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// How much of a method the question looks at. The analyzer cannot run the lowering, so it sees the forms of the source;
/// the generator adds those that only the lowered state machine shows.
/// </summary>
internal enum CpuAnalysisStage
{
    Source,
    Lowered
}

/// <summary>
/// Whether the CPU state machine can keep a method: <see cref="StateMachineOnlyFormFinder"/> finds nothing in it and in
/// every suspending device function it reaches.
/// </summary>
internal static class StateMachineKeeping
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_sourceForms = new();
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_cudaSourceForms = new();
    private static readonly PerCompilationSymbolCache<IMethodSymbol, LoweredAnswer> s_loweredForms = new();

    /// <summary>Whether the state machine can keep <paramref name="root"/> and what it reaches.</summary>
    public static bool Keeps(GpuMember root, bool isCuda, CpuAnalysisStage stage)
    {
        foreach (var member in KernelCallClosure.Of(root, root.Model.Compilation))
        {
            if (HasForm(member, isCuda, stage))
            {
                return false;
            }
        }

        return stage != CpuAnalysisStage.Lowered || FindOutOfOrder(root).IsEmpty;
    }

    // [WHY] A split around a using is kept only next to statements that keep the C# order (UsingSplitOrder), and the
    // statement that does not may be in another method that the same kernel reaches.
    // The members with such a split, when some member does not keep the order; empty otherwise
    private static ImmutableArray<GpuMember> FindOutOfOrder(GpuMember root)
    {
        var around = ImmutableArray<GpuMember>.Empty;
        var keepsOrder = true;
        foreach (var member in KernelCallClosure.Of(root, root.Model.Compilation))
        {
            var answer = GetLoweredAnswer(member);
            keepsOrder &= answer.KeepsOrder;
            if (answer.SplitsAroundUsing)
            {
                around = around.Add(member);
            }
        }

        return keepsOrder ? ImmutableArray<GpuMember>.Empty : around;
    }

    /// <summary>
    /// Those of <paramref name="root"/> and what it reaches whose own body holds a form that the state machine cannot
    /// keep; empty when <see cref="Keeps"/>.
    /// </summary>
    public static ImmutableArray<GpuMember> FindNotKept(GpuMember root, bool isCuda, CpuAnalysisStage stage)
    {
        var notKept = ImmutableArray<GpuMember>.Empty;
        foreach (var member in KernelCallClosure.Of(root, root.Model.Compilation))
        {
            if (HasForm(member, isCuda, stage))
            {
                notKept = notKept.Add(member);
            }
        }

        if (stage == CpuAnalysisStage.Lowered)
        {
            foreach (var member in FindOutOfOrder(root))
            {
                if (!HasForm(member, isCuda, stage))
                {
                    notKept = notKept.Add(member);
                }
            }
        }

        return notKept;
    }

    /// <summary>
    /// Whether the state machine of <paramref name="root"/>, or of a device function it reaches, runs past a split point
    /// that no state boundary was made for, reported or not.
    /// </summary>
    /// <remarks>
    /// [WHY] Not a question about the findings: they leave out a split point whose place the analyzer checks, also where
    /// it then reports nothing (a CUDA build, a grid barrier in a function that every path runs on stacks).
    /// </remarks>
    public static bool LeavesSplitPointUnsplit(GpuMember root)
    {
        foreach (var member in KernelCallClosure.Of(root, root.Model.Compilation))
        {
            if (GetLoweredAnswer(member).LeavesSplitPointUnsplit)
            {
                return true;
            }
        }

        return !FindOutOfOrder(root).IsEmpty;
    }

    /// <summary>
    /// Records the answer for the lowered body of <paramref name="plan"/>, which the caller lowers for its own output,
    /// so that <see cref="Keeps"/> does not lower the method a second time.
    /// </summary>
    public static void RecordLowered(in MethodEmissionPlan plan)
    {
        if (plan.Symbol is { } symbol && plan.Lowered is { } lowered)
        {
            s_loweredForms.For(plan.SemanticModel.Compilation)
                .TryAdd(symbol.OriginalDefinition, Answer(lowered, plan.SemanticModel));
        }
    }

    /// <summary>
    /// The first form that the state machine cannot keep in <paramref name="root"/> or in what it reaches, those of the
    /// sources first; <see langword="null"/> when it keeps them all.
    /// </summary>
    /// <remarks>
    /// [WHY] A split point that is left unsplit is no form of a CUDA build: the GPU runs it, and the build has no state
    /// machine of a kernel.
    /// </remarks>
    public static StateMachineOnlyFinding? FindFirstForm(GpuMember root, bool isCuda)
    {
        var members = KernelCallClosure.Of(root, root.Model.Compilation);
        foreach (var member in members)
        {
            var found = FindSourceForms(member, isCuda);
            if (!found.IsEmpty)
            {
                return found[0];
            }
        }

        foreach (var member in members)
        {
            if (FindLoweredForms(member) is not { } lowered)
            {
                continue;
            }

            foreach (var finding in lowered)
            {
                if (!isCuda || finding.Form != StateMachineOnlyForm.SplitPointInUnsplitStatement)
                {
                    return finding;
                }
            }
        }

        if (isCuda)
        {
            return null;
        }

        foreach (var member in FindOutOfOrder(root))
        {
            if (TryLower(member, out var lowered) && lowered is not null &&
                StateMachineOnlyFormFinder.FindSplitsAroundUsing(lowered, member.Model) is [var finding, ..])
            {
                return finding;
            }
        }

        return null;
    }

    private static bool HasForm(GpuMember member, bool isCuda, CpuAnalysisStage stage) =>
        HasSourceForm(member, isCuda) || (stage == CpuAnalysisStage.Lowered && GetLoweredAnswer(member).HasForm);

    private static bool HasSourceForm(GpuMember member, bool isCuda)
    {
        var cache = (isCuda ? s_cudaSourceForms : s_sourceForms).For(member.Model.Compilation);
        var key = member.Method.OriginalDefinition;
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var found = !FindSourceForms(member, isCuda).IsEmpty;
        cache.TryAdd(key, found);
        return found;
    }

    private static LoweredAnswer GetLoweredAnswer(GpuMember member)
    {
        var cache = s_loweredForms.For(member.Model.Compilation);
        var key = member.Method.OriginalDefinition;
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        // A body that cannot be lowered has no state machine to keep it; the generator reports the exception itself
        // for the same method (CURI0048)
        var answer = !TryLower(member, out var lowered)
            ? new LoweredAnswer(HasForm: true, LeavesSplitPointUnsplit: true, SplitsAroundUsing: false,
                KeepsOrder: false)
            : lowered is null
                ? new LoweredAnswer(HasForm: false, LeavesSplitPointUnsplit: false, SplitsAroundUsing: false,
                    KeepsOrder: true)
                : Answer(lowered, member.Model);
        cache.TryAdd(key, answer);
        return answer;
    }

    private static ImmutableArray<StateMachineOnlyFinding> FindSourceForms(GpuMember member, bool isCuda) =>
        StateMachineOnlyFormFinder.FindInSource(
            member.Declaration,
            member.Model,
            new StateMachineOnlySourceContext(
                BuildsCpuPaths: true, IsCuda: isCuda, NeedsManagedStateMachines: true));

    // The forms of the lowered body; none for a method that is not lowered, null for one that cannot be
    private static ImmutableArray<StateMachineOnlyFinding>? FindLoweredForms(GpuMember member) =>
        !TryLower(member, out var lowered)
            ? null
            : lowered is null
                ? ImmutableArray<StateMachineOnlyFinding>.Empty
                : StateMachineOnlyFormFinder.FindAfterLowering(lowered, member.Model);

    // The state machine of a method, null for one that has none; false when the body cannot be lowered
    private static bool TryLower(GpuMember member, out LoweredStateMachine? lowered)
    {
        try
        {
            lowered = MethodEmissionPlan.Create(
                member.Declaration, member.Model, StackOnlyExecution.IsKernel(member.Method)).Lowered;
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            lowered = null;
            return false;
        }
    }

    private static LoweredAnswer Answer(LoweredStateMachine lowered, SemanticModel model) =>
        new(!StateMachineOnlyFormFinder.FindAfterLowering(lowered, model).IsEmpty, !lowered.UnsplitPoints.IsEmpty,
            !lowered.SplitsAroundUsing.IsEmpty, lowered.KeepsOrder);

    // What the lowered body of one method answers: a form is found in it, a split point is left unsplit in it, a split
    // around a using needs the C# order everywhere, and every split keeps that order
    private readonly record struct LoweredAnswer(bool HasForm, bool LeavesSplitPointUnsplit, bool SplitsAroundUsing,
        bool KeepsOrder);
}
