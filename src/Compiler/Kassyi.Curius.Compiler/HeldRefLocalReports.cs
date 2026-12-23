using Kassyi.Curius.Compiler.Aot;
using Kassyi.Curius.Compiler.Instantiation;
using Kassyi.Curius.Compiler.Marshaling;
using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Compiler.Targets;
using Kassyi.Curius.Compiler.Transpiler.Managed;

namespace Kassyi.Curius.Compiler;

// The generator's own reports of the ref locals and spans that the CPU state machines would keep in their frames
// (HeldRefLocalSite), and, when a CPU path is set to stacks, of the cross-barrier locals of the kernels that fall back
// to a state machine there (the safety net of CrossBarrierLocals)
internal static class HeldRefLocalReports
{
    internal readonly record struct KernelStackStatus(
        string KernelName,
        string MessageName,
        bool RunsOnNativeStack,
        bool RunsOnManagedStack,
        StateMachineFallback NativeFallback);

    internal static EquatableArray<KernelStackStatus> CreateKernelStackStatuses(
        ImmutableArray<TranspiledKernelResult> kernels)
    {
        var builder = ImmutableArray.CreateBuilder<KernelStackStatus>(kernels.Length);
        foreach (var kernel in kernels)
        {
            builder.Add(new KernelStackStatus(
                kernel.Host.KernelName,
                kernel.Host.MessageName,
                kernel.RunsOnNativeStack,
                // A managed launch that CURI0138 stops runs no state machine either, so it does not fall back to one
                kernel.ManagedStackSource.Length > 0 || kernel.Host.ManagedMode == ManagedKernelMode.Stopped,
                kernel.NativeFallback));
        }

        return builder.MoveToImmutable().AsEquatableArray();
    }

    private readonly record struct FallbackContext(
        string KernelMessageName,
        string PathLabel,
        string WhySentence);

    private readonly record struct FallbackMethodTarget(
        MethodDeclarationSyntax Declaration,
        SemanticModel Model,
        FallbackContext Context);

    // CURI0003 at the ref locals that the CPU state machines would keep in their frames (HeldRefLocalSite), CURI0039 and
    // CURI0121 (which only the generator reports; a goto across a barrier is CURI0040, the analyzer's); a device
    // function's sites once, however many results it has. A CUDA build emits managed state machines only for the
    // device functions it exports, so it reports only their CURI0121 (ChainedLabelJumpChecks.FindReported). A held ref
    // or span site of a method that no path runs as a state machine (CpuModelChoice.FindStateMachineReason) is not
    // reported. When a project switch asks for stacks on a CPU path, a method that belongs to a fallback kernel
    // closure is reported all the same, and any kernel falling back to the state machine triggers the safety net.
    internal static void ReportHeldRefLocals(SourceProductionContext context,
        ImmutableArray<EquatableArray<HeldRefLocalSite>> kernels,
        ImmutableArray<EquatableArray<HeldRefLocalSite>> devices,
        GeneratorConfig config,
        Compilation compilation,
        EquatableArray<KernelStackStatus> kernelStatuses,
        EquatableArray<StateMachineFallback> managedFallbacks)
    {
        if (config.IsCuda && !config.ExportDeviceCode)
        {
            return;
        }

        var fallbackClosures = CpuModelConfiguration.MayFallBackToStateMachine(config.Models) &&
                               !kernelStatuses.IsDefaultOrEmpty
            ? CollectFallbackClosures(config.Models, compilation, kernelStatuses, managedFallbacks)
            : default;
        HashSet<(string Id, Location Location)>? reportedSafetyNet = !fallbackClosures.Targets.IsDefaultOrEmpty ? [] : null;

        var reported = new HashSet<HeldRefLocalSite>();
        foreach (var sites in config.IsCuda ? devices : kernels.AddRange(devices))
        {
            foreach (var site in sites)
            {
                if ((!config.IsCuda || site.IsChainedLabelGoto) && reported.Add(site))
                {
                    if (!site.IsChainedLabelGoto &&
                        site.TryFindEnclosingMethod(compilation, out var method, out var decl, out var model))
                    {
                        if (CpuModelChoice.FindStateMachineReason(
                                method, decl, model, config.Models, CpuAnalysisStage.Lowered) is { } reason)
                        {
                            ReportHeldRefSite(context, compilation, site,
                                StackOnlyExecution.FormatRefStructReason(method, reason),
                                reportedSafetyNet);
                            continue;
                        }

                        if (fallbackClosures.ByMethod is not null &&
                            fallbackClosures.ByMethod.TryGetValue(
                                GenericExpansion.GetCanonicalDefinition(method), out var fallback))
                        {
                            ReportHeldRefSite(context, compilation, site,
                                StackOnlyExecution.FormatSafetyNetRefStructReason(
                                    fallback.KernelMessageName, fallback.PathLabel, fallback.WhySentence),
                                reportedSafetyNet);
                        }

                        continue;
                    }

                    ReportHeldRefSite(context, compilation, site,
                        StackOnlyExecution.DefaultRefStructReason, reportedSafetyNet);
                }
            }
        }

        if (!fallbackClosures.Targets.IsDefaultOrEmpty && reportedSafetyNet is not null)
        {
            ReportFallbackCrossBarrierLocals(context, fallbackClosures.Targets, reportedSafetyNet);
        }
    }

    private static void ReportHeldRefSite(
        SourceProductionContext context,
        Compilation compilation,
        HeldRefLocalSite site,
        string refStructReasonTail,
        HashSet<(string Id, Location Location)>? reportedSafetyNet)
    {
        var diagnostic = site.CreateDiagnostic(compilation, refStructReasonTail);
        reportedSafetyNet?.Add((diagnostic.Id, diagnostic.Location));
        context.ReportDiagnostic(diagnostic);
    }

    private static (Dictionary<IMethodSymbol, FallbackContext>? ByMethod, ImmutableArray<FallbackMethodTarget> Targets)
        CollectFallbackClosures(
            CpuBarrierModels models,
            Compilation compilation,
            EquatableArray<KernelStackStatus> kernelStatuses,
            EquatableArray<StateMachineFallback> managedFallbacks)
    {
        // Only a path set to stacks falls back; what the other paths run is reported by the decision (CpuModelChoice)
        var onNative = CpuModelConfiguration.ProjectRequest(models, CpuPath.Native) == CpuModelRequest.Stack;
        var onManaged = CpuModelConfiguration.ProjectRequest(models, CpuPath.Managed) == CpuModelRequest.Stack;
        var hasFallback = kernelStatuses
            .AsStackEnumerable()
            .Any((onNative, onManaged), static (status, paths) =>
                (paths.onNative && !status.RunsOnNativeStack) || (paths.onManaged && !status.RunsOnManagedStack));
        if (!hasFallback)
        {
            return (null, default);
        }

        var managedReasons = new Dictionary<string, StateMachineReason>(StringComparer.Ordinal);
        if (!managedFallbacks.IsDefaultOrEmpty)
        {
            foreach (var fallback in managedFallbacks)
            {
                if (!managedReasons.ContainsKey(fallback.MethodName))
                {
                    managedReasons.Add(fallback.MethodName, fallback.Reason);
                }
            }
        }

        var kernelsByName = KernelCallClosure.GetKernels(compilation);
        var byMethod = new Dictionary<IMethodSymbol, FallbackContext>(SymbolEqualityComparer.Default);
        var targets = ImmutableArray.CreateBuilder<FallbackMethodTarget>();

        foreach (var status in kernelStatuses)
        {
            var nativeFallsBack = onNative && !status.RunsOnNativeStack;
            if (!nativeFallsBack && (!onManaged || status.RunsOnManagedStack))
            {
                continue;
            }

            if (!kernelsByName.TryGetValue(status.KernelName, out var kernelEntry))
            {
                continue;
            }

            string pathLabel;
            string whySentence;
            if (nativeFallsBack)
            {
                pathLabel = "native";
                whySentence = status.NativeFallback.HasValue
                    ? status.NativeFallback.Reason.Sentence
                    : StateMachineReason.ForNative(NativeStackObstacle.StackBodyLowering)?.Sentence ??
                      "its body could not be lowered for the stack model";
            }
            else
            {
                pathLabel = "managed";
                whySentence = managedReasons.TryGetValue(status.MessageName, out var managedReason)
                    ? managedReason.Sentence
                    : ManagedStackEligibility.FindKernelReason(kernelEntry.Method, compilation)?.Sentence ??
                      "its stack form could not be generated";
            }

            CollectFallbackClosureTargets(models, compilation, kernelEntry,
                new FallbackContext(status.MessageName, pathLabel, whySentence), byMethod, targets);
        }

        return targets.Count > 0
            ? (byMethod, targets.ToImmutable())
            : (null, ImmutableArray<FallbackMethodTarget>.Empty);
    }

    private static void ReportFallbackCrossBarrierLocals(
        SourceProductionContext context,
        ImmutableArray<FallbackMethodTarget> targets,
        HashSet<(string Id, Location Location)> reported)
    {
        foreach (var target in targets)
        {
            foreach (var finding in StateMachineOnlyFormFinder.FindHeldLocals(target.Declaration, target.Model))
            {
                var descriptor = finding.Form == StateMachineOnlyForm.HeldRefStruct
                    ? CuriusDiagnostics.CrossBarrierRefStructProhibited
                    : CuriusDiagnostics.CrossBarrierLocalPointerProhibited;
                if (!reported.Add((descriptor.Id, finding.Location)))
                {
                    continue;
                }

                if (finding.Form == StateMachineOnlyForm.HeldRefStruct)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        descriptor,
                        finding.Location,
                        finding.Name,
                        StackOnlyExecution.FormatSafetyNetRefStructReason(
                            target.Context.KernelMessageName,
                            target.Context.PathLabel,
                            target.Context.WhySentence)));
                }
                else
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        descriptor,
                        finding.Location,
                        StackOnlyExecution.FormatSafetyNetLocalPointerReason(
                            target.Context.KernelMessageName,
                            target.Context.PathLabel,
                            target.Context.WhySentence)));
                }
            }
        }
    }

    private static void CollectFallbackClosureTargets(
        CpuBarrierModels models,
        Compilation compilation,
        GpuMember kernelEntry,
        FallbackContext fallbackContext,
        Dictionary<IMethodSymbol, FallbackContext> byMethod,
        ImmutableArray<FallbackMethodTarget>.Builder targets)
    {
        foreach (var (method, declaration, model) in KernelCallClosure.Of(kernelEntry, compilation))
        {
            if (!CpuModelChoice.RunsOnStacksOnEveryPath(
                    method, declaration, model, models, CpuAnalysisStage.Lowered))
            {
                continue;
            }

            var definition = GenericExpansion.GetCanonicalDefinition(method);
            if (!byMethod.ContainsKey(definition))
            {
                byMethod.Add(definition, fallbackContext);
                targets.Add(new FallbackMethodTarget(declaration, model, fallbackContext));
            }
        }
    }
}
