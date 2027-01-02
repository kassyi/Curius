using Kassyi.Curius.Compiler.Models;

#pragma warning disable SA1402 // The decision is the vocabulary of the predicate beside it

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The model of one method on one CPU path, and why it is not <see cref="CpuModel.Stack"/>.
/// </summary>
/// <param name="Model">The model the method runs on.</param>
/// <param name="Reason">Why the method does not run on stacks; <see langword="null"/> when it does.</param>
internal readonly record struct CpuModelDecision(CpuModel Model, StateMachineReason? Reason);

/// <summary>
/// Which model a kernel or suspending device function runs on, on each CPU path. The diagnostics ask it which state
/// machine forms they report, and the emitters which form to write.
/// </summary>
/// <remarks>
/// <para>
/// Plan only: it returns values and writes nothing. A kernel asks for a model with its <c>[GpuKernel]</c> attribute, and
/// otherwise the project switch of the path does. With neither (<see cref="CpuModelRequest.Auto"/>), the state machine
/// runs what it can keep (<see cref="StateMachineKeeping"/>), the stack form of the path runs the rest, and what neither
/// can run is <see cref="CpuModel.Error"/>. A project switch of <c>Stack</c> falls back to the state machine where the
/// stack form cannot run the kernel; the attribute does not, because it is a request for that one kernel.
/// </para>
/// <para>
/// A device function has no request of its own: it runs on each model that a kernel reaching it runs on.
/// </para>
/// </remarks>
internal static class CpuModelChoice
{
    private const string NoNativeStacks =
        "this build has no native CPU stacks (they need a Windows or x86-64 Linux target, and x64 when " +
        "AddressSanitizer is on under Windows)";

    // [WHY] Every device function asks for the decision of each kernel that reaches it, and a decision walks all that
    // its kernel reaches: without the cache the work grows with functions x kernels x calls. A build has one set of
    // models, so the outer dictionary stays small
    private static readonly ConcurrentDictionary<(CpuBarrierModels Models, CpuPath Path, CpuAnalysisStage Stage),
        PerCompilationSymbolCache<IMethodSymbol, CpuModelDecision>> s_kernelDecisions = new();

    /// <summary>
    /// What is asked of <paramref name="method"/> on <paramref name="path"/>, and whether its own attribute asks. A
    /// device function has no attribute of its own to ask with.
    /// </summary>
    public static (CpuModelRequest Request, bool FromAttribute) GetRequest(
        IMethodSymbol method,
        CpuBarrierModels models,
        CpuPath path)
    {
        var attribute = StackOnlyExecution.IsKernel(method) ? method.GetRequestedCpuModel() : CpuModelRequest.Auto;
        return attribute == CpuModelRequest.Auto
            ? (CpuModelConfiguration.ProjectRequest(models, path), false)
            : (attribute, true);
    }

    /// <summary>The model of <paramref name="method"/> on <paramref name="path"/>.</summary>
    /// <param name="method">A kernel or a device function.</param>
    /// <param name="declaration">The declaration that holds the body of <paramref name="method"/>.</param>
    /// <param name="model">The semantic model of <paramref name="declaration"/>.</param>
    /// <param name="models">What the project asks for and what it builds.</param>
    /// <param name="path">The CPU path.</param>
    /// <param name="stage">Which forms count: those of the source, or also those of the lowered body.</param>
    public static CpuModelDecision Decide(
        IMethodSymbol method,
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        CpuBarrierModels models,
        CpuPath path,
        CpuAnalysisStage stage)
    {
        var member = new GpuMember(method, declaration, model);
        if (StackOnlyExecution.IsKernel(method))
        {
            return DecideKernel(member, models, path, stage);
        }

        // No kernel closure holds an operator, an accessor or another member without the device function attribute, so
        // nothing tells which model runs it: only the project switch Stack takes it off the state machine
        return method.HasDeviceFunctionAttribute() ||
               CpuModelConfiguration.ProjectRequest(models, path) == CpuModelRequest.Stack
            ? DecideDeviceFunction(member, models, path, stage)
            : new CpuModelDecision(CpuModel.StateMachine, StackOnlyExecution.DefaultStateMachine);
    }

    /// <summary>
    /// Whether <paramref name="method"/> runs on stacks on every CPU path: each path has no reason to run it as a state
    /// machine. A CUDA-only project builds no CPU path; with no <c>Stack</c> switch it is judged as if it built both.
    /// </summary>
    public static bool RunsOnStacksOnEveryPath(
        IMethodSymbol method,
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        CpuBarrierModels models,
        CpuAnalysisStage stage) =>
        (models.BuildsCpuPaths ||
         (CpuModelConfiguration.ProjectRequest(models, CpuPath.Native) != CpuModelRequest.Stack &&
          CpuModelConfiguration.ProjectRequest(models, CpuPath.Managed) != CpuModelRequest.Stack)) &&
        FindStateMachineReason(method, declaration, model, models, stage) is null;

    /// <summary>
    /// Why a form that only the state machine cannot keep is reported in <paramref name="method"/>, or
    /// <see langword="null"/> when no path runs it as a state machine.
    /// <see cref="StackOnlyExecution.DefaultStateMachine"/> comes first: a path asked to run the state machine keeps the
    /// whole method on it whatever the method is. Otherwise the reason of the native path, then of the managed one.
    /// </summary>
    public static StateMachineReason? FindStateMachineReason(
        IMethodSymbol method,
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        CpuBarrierModels models,
        CpuAnalysisStage stage)
    {
        // A kernel under a project switch of StateMachine needs no analysis
        if (StackOnlyExecution.IsKernel(method) &&
            (GetRequest(method, models, CpuPath.Native) == (CpuModelRequest.StateMachine, false) ||
             GetRequest(method, models, CpuPath.Managed) == (CpuModelRequest.StateMachine, false)))
        {
            return StackOnlyExecution.DefaultStateMachine;
        }

        var native = Decide(method, declaration, model, models, CpuPath.Native, stage).Reason;
        var managed = Decide(method, declaration, model, models, CpuPath.Managed, stage).Reason;
        return native == StackOnlyExecution.DefaultStateMachine || managed == StackOnlyExecution.DefaultStateMachine
            ? StackOnlyExecution.DefaultStateMachine
            : native ?? managed;
    }

    /// <summary>
    /// Whether the suspending device function <paramref name="function"/> needs its stack form on
    /// <paramref name="path"/>: the project switch asks for stacks, or a kernel that reaches it runs on them.
    /// </summary>
    public static bool NeedsStackForm(
        IMethodSymbol function,
        Compilation compilation,
        CpuBarrierModels models,
        CpuPath path) =>
        models.BuildsCpuPaths &&
        (CpuModelConfiguration.ProjectRequest(models, path) == CpuModelRequest.Stack ||
         KernelCallClosure.KernelsReaching(function, compilation)
             .AsStackEnumerable()
             .Any((models, path), static (kernel, state) =>
                 DecideKernel(kernel, state.models, state.path, CpuAnalysisStage.Lowered).Model == CpuModel.Stack));

    /// <summary>
    /// Whether the module leaves out the state machine form of the device function on <paramref name="path"/>: it, or a
    /// device function it reaches, holds a form that a state machine cannot keep, and no kernel runs that one as a state
    /// machine. A caller is left out with its callee, whose state machine it would name. This holds under the project
    /// switch <c>Stack</c> too: a kernel that falls back to a state machine there is reported at the form. A project
    /// that builds no CPU path only exports the forms, so its records decide (<see cref="OmitsExportedStateMachines"/>).
    /// </summary>
    public static bool OmitsStateMachineForm(
        IMethodSymbol function,
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        CpuBarrierModels models,
        CpuPath path) =>
        models.BuildsCpuPaths
            ? StateMachineKeeping.FindNotKept(
                    new GpuMember(function, declaration, model), isCuda: false, CpuAnalysisStage.Lowered)
                .AsStackEnumerable()
                .Any((models, path), static (member, state) =>
                    Decide(member.Method, member.Declaration, member.Model, state.models, state.path,
                        CpuAnalysisStage.Lowered).Model == CpuModel.Stack)
            : OmitsExportedStateMachines(function, declaration, model, models);

    /// <summary>
    /// Whether the export records of the device function leave out its state machines: another assembly must not run a
    /// state machine that cannot keep the function, or one it reaches. A split point that is left unsplit always leaves
    /// them out. Another form does not where the build of this assembly reports it as an error; nothing reports it where
    /// every path of this assembly runs that function on stacks.
    /// </summary>
    /// <remarks>
    /// [WHY] The split points are asked for in every build, whatever the analyzer reports: it reports none in a build
    /// without CPU paths, and no <c>Gpu.SyncGrid()</c> in a function that every path runs on stacks.
    /// </remarks>
    public static bool OmitsExportedStateMachines(
        IMethodSymbol function,
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        CpuBarrierModels models) =>
        StateMachineKeeping.LeavesSplitPointUnsplit(new GpuMember(function, declaration, model)) ||
        StateMachineKeeping.FindNotKept(
                new GpuMember(function, declaration, model), !models.BuildsCpuPaths, CpuAnalysisStage.Lowered)
            .AsStackEnumerable()
            .Any(models, static (member, state) =>
                FindStateMachineReason(member.Method, member.Declaration, member.Model, state,
                    CpuAnalysisStage.Lowered) is null);

    /// <summary>
    /// Whether a kernel that reaches the device function <paramref name="function"/> may fall back to the state machine
    /// after the decision: the project switch <c>Stack</c> moved it to stacks, and only the generator sees that its
    /// stack form cannot be written. A kernel whose attribute asks for stacks does not fall back. A function that no
    /// kernel reaches may be run by a kernel of another assembly.
    /// </summary>
    public static bool MayFallBackToStateMachine(
        IMethodSymbol function,
        Compilation compilation,
        CpuBarrierModels models)
    {
        if (!CpuModelConfiguration.MayFallBackToStateMachine(models))
        {
            return false;
        }

        var kernels = KernelCallClosure.KernelsReaching(function, compilation);
        return kernels.IsEmpty || kernels
            .AsStackEnumerable()
            .Any(models, static (kernel, state) =>
                GetRequest(kernel.Method, state, CpuPath.Native) == (CpuModelRequest.Stack, false) ||
                GetRequest(kernel.Method, state, CpuPath.Managed) == (CpuModelRequest.Stack, false));
    }

    private static CpuModelDecision DecideKernel(
        GpuMember kernel,
        CpuBarrierModels models,
        CpuPath path,
        CpuAnalysisStage stage)
    {
        var decisions = s_kernelDecisions
            .GetOrAdd((models, path, stage), static _ => new())
            .For(kernel.Model.Compilation);
        return decisions.TryGetValue(kernel.Method, out var known)
            ? known
            : decisions.GetOrAdd(kernel.Method, ComputeKernelDecision(kernel, models, path, stage));
    }

    private static CpuModelDecision ComputeKernelDecision(
        GpuMember kernel,
        CpuBarrierModels models,
        CpuPath path,
        CpuAnalysisStage stage)
    {
        var (request, fromAttribute) = GetRequest(kernel.Method, models, path);
        switch (request)
        {
            case CpuModelRequest.StateMachine:
                return OnStateMachine(kernel, models, stage, fromAttribute
                    ? new StateMachineReason(path, "CpuExecutionModel",
                        "it specifies CpuExecutionModel.StateMachine")
                    : StackOnlyExecution.DefaultStateMachine);

            case CpuModelRequest.Stack when fromAttribute:
                return FindRequestedStackObstacle(kernel, models, path) is { } refused
                    ? new CpuModelDecision(CpuModel.Error, refused with
                    {
                        Lead = $"kernel '{KernelHostNames.GetMessageName(kernel.Method)}' specifies " +
                               "CpuExecutionModel.Stack and cannot run on CPU stacks"
                    })
                    : new CpuModelDecision(CpuModel.Stack, null);

            case CpuModelRequest.Stack:
                // The project switch keeps the state machine where the stack form cannot run the kernel
                return models.BuildsCpuPaths && FindStackObstacle(kernel, path) is { } fallback
                    ? new CpuModelDecision(CpuModel.StateMachine, fallback)
                    : new CpuModelDecision(CpuModel.Stack, null);

            case CpuModelRequest.Auto:
                var hasStacks = path != CpuPath.Native || models.NativeStacksAvailable;
                var isKept = !hasStacks || StateMachineKeeping.Keeps(kernel, !models.BuildsCpuPaths, stage);
                // A using whose order is only not proven moves the kernel to stacks, and is no error without them
                var prefersStacks = isKept && hasStacks && stage == CpuAnalysisStage.Lowered &&
                                    StateMachineKeeping.PrefersStacks(kernel);
                if (isKept && !prefersStacks)
                {
                    return OnStateMachine(kernel, models, stage, StackOnlyExecution.DefaultStateMachine);
                }

                var stackObstacle = FindStackObstacle(kernel, path) ?? FindNoBarrierObstacle(kernel, path);
                if (isKept && stackObstacle is not null)
                {
                    return OnStateMachine(kernel, models, stage, StackOnlyExecution.DefaultStateMachine);
                }

                return stackObstacle is { } obstacle
                    ? new CpuModelDecision(CpuModel.Error, obstacle with
                    {
                        Lead = $"kernel '{KernelHostNames.GetMessageName(kernel.Method)}' is CpuExecutionModel.Auto " +
                               "and cannot run on CPU stacks"
                    })
                    : new CpuModelDecision(CpuModel.Stack, null);

            default:
                throw new ArgumentOutOfRangeException(nameof(models), request, null);
        }
    }

    private static CpuModelDecision OnStateMachine(
        GpuMember member,
        CpuBarrierModels models,
        CpuAnalysisStage stage,
        StateMachineReason reason) =>
        new(StateMachineKeeping.Keeps(member, !models.BuildsCpuPaths, stage) ? CpuModel.StateMachine : CpuModel.Error,
            reason);

    private static CpuModelDecision DecideDeviceFunction(
        GpuMember function,
        CpuBarrierModels models,
        CpuPath path,
        CpuAnalysisStage stage)
    {
        var request = CpuModelConfiguration.ProjectRequest(models, path);
        var compilation = function.Model.Compilation;
        if (request == CpuModelRequest.Stack && models.BuildsCpuPaths &&
            FindStackObstacle(function, path) is { } obstacle)
        {
            return new CpuModelDecision(CpuModel.StateMachine, obstacle);
        }

        var defaultsToStacks = request == CpuModelRequest.Stack ||
                               (request == CpuModelRequest.Auto &&
                                (path != CpuPath.Native || models.NativeStacksAvailable));
        var kernels = KernelCallClosure.KernelsReaching(function.Method, compilation);
        StateMachineReason? failed = null;
        StateMachineReason? onStateMachine = null;
        foreach (var kernel in kernels)
        {
            var decision = DecideKernel(kernel, models, path, stage);
            if (decision.Model == CpuModel.Stack)
            {
                continue;
            }

            var reason = GetRequest(kernel.Method, models, path) switch
            {
                (CpuModelRequest.StateMachine, true) => OfStateMachineKernel(kernel, path),
                (CpuModelRequest.Stack, false) when decision.Reason is { } fallback =>
                    OfFallbackKernel(kernel, fallback),
                _ => decision.Reason ?? StackOnlyExecution.DefaultStateMachine
            };
            if (decision.Model == CpuModel.Error)
            {
                failed ??= reason;
            }
            else
            {
                onStateMachine ??= reason;
            }
        }

        if ((failed ?? onStateMachine) is { } found)
        {
            return OnStateMachine(function, models, stage, found);
        }

        // Every kernel that reaches it runs it on stacks. A function that no kernel reaches (a library export) is
        // reported only when the state machine is what the path runs
        return defaultsToStacks || !kernels.IsEmpty
            ? new CpuModelDecision(CpuModel.Stack, null)
            : OnStateMachine(function, models, stage, StackOnlyExecution.DefaultStateMachine);
    }

    private static StateMachineReason OfStateMachineKernel(GpuMember kernel, CpuPath path) =>
        new(path, "CpuExecutionModel",
            $"kernel '{KernelHostNames.GetMessageName(kernel.Method)}' specifies CpuExecutionModel.StateMachine");

    // The sentence of the reason is about the kernel, and the diagnostic is at the device function
    private static StateMachineReason OfFallbackKernel(GpuMember kernel, StateMachineReason fallback) => fallback with
    {
        Lead = $"kernel '{KernelHostNames.GetMessageName(kernel.Method)}' runs on the CPU state machine",
        Sentence = $"{fallback.PathName} path, {fallback.Sentence}"
    };

    // Why the stack form of the path cannot run the method, or null when it can. A barrier-free method has no native
    // obstacle here and a managed one of its own (NativeStackObstacle.NoBlockBarrier)
    private static StateMachineReason? FindStackObstacle(GpuMember member, CpuPath path)
    {
        var (method, declaration, model) = member;
        var isKernel = StackOnlyExecution.IsKernel(method);
        return path switch
        {
            CpuPath.Native => StateMachineReason.ForNative(isKernel
                ? NativeStackEligibility.Classify(method, declaration, model)
                : NativeStackEligibility.ClassifyDeviceFunction(declaration, model)),
            CpuPath.Managed => isKernel
                ? ManagedStackEligibility.FindKernelReason(method, model.Compilation) ??
                  FindLauncherObstacle(method, model)
                : ManagedStackEligibility.FindFunctionReason(method, model.Compilation),
            _ => throw new ArgumentOutOfRangeException(nameof(path), path, null)
        };
    }

    // The launcher starts a stack form only where the managed path runs a copy of the kernel's body; the parameters and
    // the instance kernel, which it also checks, are reasons of ManagedStackEligibility already
    // [WHY] A launch that CURI0138 stops runs nothing, so it is no reason to refuse the kernel, whose native and CUDA
    // code is correct
    private static StateMachineReason? FindLauncherObstacle(IMethodSymbol kernel, SemanticModel model) =>
        KernelHostModel.PlanManagedMode(kernel, model).Mode is ManagedKernelMode.Copy or ManagedKernelMode.Stopped
            ? null
            : new StateMachineReason(CpuPath.Managed, "NoManagedCopy",
                "the managed path runs no copy of its body");

    // Auto moves a kernel to stacks only where the stack form has something to run; with no barrier, the state machine
    // forms that brought it here cannot be explained, so it is not moved
    private static StateMachineReason? FindNoBarrierObstacle(GpuMember kernel, CpuPath path) =>
        path == CpuPath.Native &&
        NativeStackEligibility.Classify(kernel.Method, kernel.Declaration, kernel.Model) ==
        NativeStackObstacle.NoBlockBarrier
            ? new StateMachineReason(path, nameof(NativeStackObstacle.NoBlockBarrier),
                "it does not reach a barrier or warp collective")
            : null;

    // Why the attribute's request for stacks is refused. A kernel without a barrier or warp collective has nothing to
    // run on a stack, so that is no reason to refuse it
    private static StateMachineReason? FindRequestedStackObstacle(
        GpuMember kernel,
        CpuBarrierModels models,
        CpuPath path)
    {
        if (path == CpuPath.Native && !models.NativeStacksAvailable)
        {
            return new StateMachineReason(path, "NoNativeStacks", NoNativeStacks);
        }

        return FindStackObstacle(kernel, path) is { } obstacle &&
               obstacle.Name != nameof(NativeStackObstacle.NoBlockBarrier)
            ? obstacle
            : null;
    }
}
