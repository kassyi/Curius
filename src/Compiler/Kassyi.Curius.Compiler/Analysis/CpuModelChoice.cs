using Kassyi.Curius.Compiler.Models;

#pragma warning disable SA1402 // The model and its decision are the vocabulary of the predicate beside them

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The model of one method on one CPU path, and why it is not <see cref="CpuModel.Stack"/>.
/// </summary>
/// <param name="Model">The model the method runs on.</param>
/// <param name="Reason">Why the method stays on the state machine; <see langword="null"/> when it runs on stacks.</param>
internal readonly record struct CpuModelDecision(CpuModel Model, StateMachineReason? Reason);

/// <summary>
/// Which model a kernel or suspending device function runs on, on each CPU path, as the diagnostics see it. The
/// diagnostics ask it which state machine forms they report, and the generator asks it which fallback to guard.
/// </summary>
/// <remarks>
/// <para>
/// Plan only: it returns values and writes nothing. Today the model of a path is the project switch of that path, and
/// the project switches decide whether a stack form is wanted; a method runs on stacks on a path when its switch says
/// <c>Stack</c> and the stack form of that path can run it (<see cref="NativeStackEligibility"/>,
/// <see cref="ManagedStackEligibility"/>). The managed launcher adds one more condition of its own: a kernel whose
/// arguments the stack form cannot take keeps the state machine (<c>ManagedStackForms</c>), and the generator's
/// fallback check catches that kernel.
/// </para>
/// <para>
/// The emitters do not ask it yet. They read the project switches (<c>GeneratorConfig.NativeBarrierModel</c>,
/// <c>GeneratorConfig.ManagedBarrierModel</c>) to choose which form to write: the state machine fallback pipeline, the
/// stack pipelines and the host launcher (<c>CpuHostLaunchEmitter</c>), which chooses the model a kernel launches on.
/// </para>
/// </remarks>
internal static class CpuModelChoice
{
    /// <summary>
    /// The model of <paramref name="method"/> on <paramref name="path"/>: the configured model of the path; under
    /// <see cref="CpuModel.Stack"/>, the stack form when the eligibility of that path allows it, the state machine
    /// with the reason of that path otherwise.
    /// </summary>
    /// <remarks>
    /// A path configured for the state machine reports <see cref="StackOnlyExecution.DefaultStateMachine"/>, which
    /// belongs to no path. A project that does not build the CPU paths has no eligibility to ask: a path configured for
    /// stacks is <see cref="CpuModel.Stack"/>.
    /// </remarks>
    public static CpuModelDecision Decide(
        IMethodSymbol method,
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        CpuBarrierModels models,
        CpuPath path)
    {
        if (CpuModelConfiguration.ConfiguredModel(models, path) == CpuModel.StateMachine)
        {
            return new CpuModelDecision(CpuModel.StateMachine, StackOnlyExecution.DefaultStateMachine);
        }

        if (!models.BuildsCpuPaths)
        {
            return new CpuModelDecision(CpuModel.Stack, null);
        }

        return FindStackObstacle(method, declaration, model, path) is { } reason
            ? new CpuModelDecision(CpuModel.StateMachine, reason)
            : new CpuModelDecision(CpuModel.Stack, null);
    }

    /// <summary>
    /// Whether <paramref name="method"/> runs on stacks on every CPU path the project builds: the project builds them,
    /// asks for stacks on each, and the stack form of each can run the method.
    /// </summary>
    public static bool RunsOnStacksOnEveryPath(
        IMethodSymbol method,
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        CpuBarrierModels models) =>
        models.BuildsCpuPaths && FindStateMachineReason(method, declaration, model, models) is null;

    /// <summary>
    /// Why <paramref name="method"/> keeps (or may keep) a state machine on a CPU path under <paramref name="models"/>,
    /// or <see langword="null"/> when it never runs as one: a path that is not configured for stacks keeps the whole
    /// method on the state machine whatever it is (<see cref="StackOnlyExecution.DefaultStateMachine"/>); otherwise the
    /// first reason of a path, native first.
    /// </summary>
    public static StateMachineReason? FindStateMachineReason(
        IMethodSymbol method,
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        CpuBarrierModels models)
    {
        if (!CpuModelConfiguration.EveryPathConfiguredForStacks(models))
        {
            return StackOnlyExecution.DefaultStateMachine;
        }

        if (!models.BuildsCpuPaths)
        {
            return null;
        }

        return Decide(method, declaration, model, models, CpuPath.Native).Reason ??
               Decide(method, declaration, model, models, CpuPath.Managed).Reason;
    }

    // Why the stack form of the path cannot run the method, or null when it can
    private static StateMachineReason? FindStackObstacle(
        IMethodSymbol method,
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        CpuPath path)
    {
        var isKernel = StackOnlyExecution.IsKernel(method);
        return path switch
        {
            CpuPath.Native => StateMachineReason.ForNative(isKernel
                ? NativeStackEligibility.Classify(method, declaration, model)
                : NativeStackEligibility.ClassifyDeviceFunction(declaration, model)),
            CpuPath.Managed => isKernel
                ? ManagedStackEligibility.FindKernelReason(method, model.Compilation)
                : ManagedStackEligibility.FindFunctionReason(method, model.Compilation),
            _ => throw new ArgumentOutOfRangeException(nameof(path), path, null)
        };
    }
}
