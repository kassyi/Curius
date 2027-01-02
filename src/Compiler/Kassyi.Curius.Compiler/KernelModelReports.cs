using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler;

// The generator's reports of a CPU model that a kernel cannot get: the state machine or the stacks that its attribute
// asks for (CURI0136, CURI0137), and a kernel that runs on stacks and whose stack form was not written (CURI0137). The
// analyzer cannot report them: it does not run the lowering, which finds some of the forms and writes the stack forms.
internal static class KernelModelReports
{
    public static void Report(SourceProductionContext context, Compilation compilation, CpuBarrierModels models,
        ImmutableArray<TranspiledKernelResult> kernels)
    {
        if (kernels.IsDefaultOrEmpty)
        {
            return;
        }

        var results = new Dictionary<string, TranspiledKernelResult>(StringComparer.Ordinal);
        foreach (var result in kernels)
        {
            results[result.Host.KernelName] = result;
        }

        foreach (var entry in KernelCallClosure.GetKernels(OpenedSources.Of(compilation)))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!results.TryGetValue(entry.Key, out var result) || result.InternalError is not null)
            {
                continue;
            }

            var kernel = entry.Value;
            if (kernel.Method.GetRequestedCpuModel() == CpuModelRequest.StateMachine)
            {
                ReportStateMachineRequest(context, models, kernel);
                continue;
            }

            ReportStacks(context, models, kernel, CpuPath.Native, !result.RunsOnNativeStack);
            ReportStacks(context, models, kernel, CpuPath.Managed, result.ManagedStackSource.Length == 0);
        }
    }

    private static void ReportStateMachineRequest(SourceProductionContext context, CpuBarrierModels models,
        GpuMember kernel)
    {
        var isCuda = !models.BuildsCpuPaths;
        if (StateMachineKeeping.Keeps(kernel, isCuda, CpuAnalysisStage.Lowered) ||
            StateMachineKeeping.FindFirstForm(kernel, isCuda) is not { } finding)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            CuriusDiagnostics.CpuStateMachineCannotKeepKernel,
            OpenedOrigins.ToUser(kernel.Declaration.Identifier.GetLocation()),
            KernelHostNames.GetMessageName(kernel.Method),
            Describe(finding),
            SourcePlace.Format(finding.Location)));
    }

    private static void ReportStacks(SourceProductionContext context, CpuBarrierModels models, GpuMember kernel,
        CpuPath path, bool hasNoStackForm)
    {
        var (request, fromAttribute) = CpuModelChoice.GetRequest(kernel.Method, models, path);
        // A project switch reports as it always did: Stack falls back, StateMachine has the diagnostics of its forms.
        // Auto reports only a kernel that it moved to stacks and that has no stack form, so the others are not analyzed
        if (!fromAttribute && (request != CpuModelRequest.Auto || !hasNoStackForm ||
                               (path == CpuPath.Native && !models.NativeStacksAvailable)))
        {
            return;
        }

        var decision = CpuModelChoice.Decide(
            kernel.Method, kernel.Declaration, kernel.Model, models, path, CpuAnalysisStage.Lowered);
        string reason;
        if (fromAttribute && decision is { Model: CpuModel.Error, Reason: { } refused })
        {
            reason = refused.Sentence;
        }
        else if (decision.Model == CpuModel.Stack && models.BuildsCpuPaths && hasNoStackForm &&
                 NeedsStackForm(kernel, path))
        {
            reason = "its stack form could not be generated";
        }
        else
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            CuriusDiagnostics.CpuStacksCannotRunKernel,
            OpenedOrigins.ToUser(kernel.Declaration.Identifier.GetLocation()),
            KernelHostNames.GetMessageName(kernel.Method),
            fromAttribute ? "specifies CpuExecutionModel.Stack" : "needs CPU stacks",
            path == CpuPath.Native ? "native" : "managed",
            reason));
    }

    // A kernel without a barrier or warp collective runs on no stack, whatever it asks for, and a managed launch that
    // CURI0138 stops runs nothing
    private static bool NeedsStackForm(GpuMember kernel, CpuPath path) => path == CpuPath.Native
        ? NativeStackEligibility.Classify(kernel.Method, kernel.Declaration, kernel.Model) !=
          NativeStackObstacle.NoBlockBarrier
        : ManagedStackEligibility.FindKernelReason(kernel.Method, kernel.Model.Compilation)?.Name !=
          nameof(NativeStackObstacle.NoBlockBarrier) &&
          KernelHostModel.PlanManagedMode(kernel.Method, kernel.Model).Mode != ManagedKernelMode.Stopped;

    private static string Describe(in StateMachineOnlyFinding finding) => finding.Form switch
    {
        StateMachineOnlyForm.HeldRefStruct => $"the ref or ref struct variable '{finding.Name}' across a barrier",
        StateMachineOnlyForm.HeldRefLocal => "a ref local from one state to another",
        StateMachineOnlyForm.HeldStackPointer => $"the stack pointer '{finding.Name}' across a barrier",
        StateMachineOnlyForm.CapturedVariableOutlivesScope =>
            $"the captured variable '{finding.Name}' across a barrier",
        StateMachineOnlyForm.StackOnlyImport =>
            $"the call of '{finding.Name}' of the assembly '{finding.Detail}', which has only a stack form,",
        StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue =>
            $"the reference that an assignment selects before the call of '{finding.Name}'",
        StateMachineOnlyForm.SuspendingCallAfterRefStructValue =>
            $"a ref struct value across the call of '{finding.Name}'",
        StateMachineOnlyForm.SplitPointInUnsplitStatement =>
            $"the place of the thread at the call of '{finding.Name}', in a statement that it does not split,",
        StateMachineOnlyForm.CallOfSuspendingStructMember => $"the barrier in the struct member '{finding.Name}'",
        _ => throw new ArgumentOutOfRangeException(nameof(finding), finding.Form, null)
    };
}
