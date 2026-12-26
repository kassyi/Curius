using Kassyi.Curius.Compiler.Aot;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler;

/// <summary>
/// Translates a kernel or a suspending device function into its native stack form, for the assembly's own native
/// module (<see cref="CpuModelChoice"/> decides which) and for the device code export records of
/// suspending device functions (<see cref="Models.GeneratorConfig.ExportDeviceCode"/>).
/// </summary>
internal static class NativeStackTranslator
{
    /// <summary>
    /// The C++ text of a kernel: its native stack form when <see cref="CpuModelChoice"/> runs it on stacks on the
    /// native path, otherwise the state machine form (<paramref name="cppSource"/>). An internal error is stated in the
    /// C++ text, as for the other dialects.
    /// </summary>
    public static KernelCppText ForKernel(NativeStackContext context, in MethodEmissionPlan plan, string cppSource,
        HashSet<string> cppIncludes, ErrorSiteTable errorSites)
    {
        var stateMachine = new KernelCppText(cppSource, GpuKernelGenerator.ToIncludes(cppIncludes),
            errorSites.Entries.AsEquatableArray());
        if (!context.Models.BuildsCpuPaths || context.TargetSymbol is not IMethodSymbol methodSymbol)
        {
            return stateMachine;
        }

        // The project switch Stack goes on to the eligibility, whose reason goes into the fallback list; a kernel asked
        // otherwise is silent about staying on the state machine
        if (CpuModelChoice.GetRequest(methodSymbol, context.Models, CpuPath.Native) !=
            (CpuModelRequest.Stack, false) &&
            CpuModelChoice.Decide(methodSymbol, plan.Declaration, plan.SemanticModel, context.Models, CpuPath.Native,
                CpuAnalysisStage.Lowered).Model != CpuModel.Stack)
        {
            return stateMachine;
        }

        var obstacle = NativeStackEligibility.Classify(methodSymbol, plan.Declaration, plan.SemanticModel);
        if (obstacle == NativeStackObstacle.StackBodyLowering &&
            NativeStackEligibility.StackBodyFailure(methodSymbol, plan.Declaration, plan.SemanticModel) is { } reason)
        {
            return stateMachine with
            {
                Source = StackBodyFailureComment(reason) + cppSource,
                NativeFallback = CreateFallback(methodSymbol, obstacle)
            };
        }

        if (obstacle != NativeStackObstacle.None)
        {
            return stateMachine with { NativeFallback = CreateFallback(methodSymbol, obstacle) };
        }

        try
        {
            var stackFailures = new FailureCollector();
            var stackErrorSites = new ErrorSiteTable();
            var stackSource = stackFailures.Apply(MethodTranspiler.GenerateCudaSource(in plan,
                stackFailures.Fail, new StackCppDialect(), out var requiredIncludesStack,
                new StructSourceCollector(), stackErrorSites));
            return stackSource.Length > 0
                ? new KernelCppText(stackSource, GpuKernelGenerator.ToIncludes(requiredIncludesStack),
                    ErrorSiteTable.MergeSites(stateMachine.ErrorSites, stackErrorSites.Entries.AsEquatableArray()),
                    RunsOnStack: true)
                : stateMachine;
        }
        catch (Exception ex)
        {
            // [WHY] Not swallowed: the kernel states the failure as #error and CURI0048 reports it
            return new KernelCppText(InternalErrorSite.CreateErrorSource(ex), default, stateMachine.ErrorSites,
                InternalError: InternalErrorSite.Create(methodSymbol.Name, ex, plan.FailureNode, plan.SemanticModel,
                    plan.Declaration.Identifier.GetLocation()));
        }
    }

    /// <summary>
    /// Translates the native stack form of a suspending device function once, whenever a kernel or the project switch
    /// runs it on native stacks (<see cref="CpuModelChoice.NeedsStackForm"/>) or the assembly exports its device code,
    /// independent of the target dialect.
    /// </summary>
    public static DeviceStackForm TranslateDeviceStackForm(NativeStackContext context, in MethodEmissionPlan plan,
        MethodDeclarationSyntax methodDeclaration)
    {
        if (plan.Kind != MethodEmissionKind.SuspendingDeviceFunction ||
            context.TargetSymbol is not IMethodSymbol methodSymbol ||
            (!context.ExportsDeviceCode && !NeedsStackForm(context, methodSymbol)))
        {
            return default;
        }

        var obstacle = NativeStackEligibility.ClassifyDeviceFunction(plan.Declaration, plan.SemanticModel);
        if (obstacle != NativeStackObstacle.None)
        {
            var fallback = context.Models.BuildsCpuPaths &&
                           CpuModelConfiguration.ProjectRequest(context.Models, CpuPath.Native) == CpuModelRequest.Stack
                ? CreateFallback(methodSymbol, obstacle)
                : default;
            return new DeviceStackForm(
                HasForm: false,
                Signature: "",
                Source: "",
                ModuleBody: "",
                Includes: null,
                Structs: null,
                ErrorSites: default,
                Failed: false,
                NativeFallback: fallback);
        }

        try
        {
            var stackFailures = new FailureCollector();
            var stackDialect = new StackCppDialect();
            var stackThrowSites = new ErrorSiteTable();
            var stackStructs = new StructSourceCollector();
            var signature = MethodTranspiler.GenerateCudaSignature(in plan, stackFailures.Fail, stackDialect);
            var stackSource = MethodTranspiler.GenerateCudaSource(in plan, stackFailures.Fail, stackDialect,
                out var requiredIncludesStack, stackStructs, throwSites: stackThrowSites);
            var moduleBody = stackFailures.Apply(stackSource);
            var failed = stackFailures.HasFailures;
            var hasForm = !failed && stackSource.Length > 0;
            return new DeviceStackForm(
                HasForm: hasForm,
                Signature: signature,
                Source: hasForm ? stackSource : "",
                ModuleBody: moduleBody,
                Includes: requiredIncludesStack,
                Structs: hasForm ? stackStructs : null,
                ErrorSites: stackThrowSites.Entries.AsEquatableArray(),
                Failed: failed);
        }
        catch (InsufficientExecutionStackException)
        {
            var location = methodDeclaration.Identifier.GetLocation();
            var failure = new TranspileFailure(CuriusDiagnostics.MethodTooComplexToCompile, location,
                [context.TargetSymbol.Name]);
            return new DeviceStackForm(
                HasForm: false,
                Signature: "",
                Source: "",
                ModuleBody: NativeModuleAssembler.FormatTranspileFailures([failure.Format()]),
                Includes: null,
                Structs: null,
                ErrorSites: default,
                Failed: true);
        }
        catch (Exception ex)
        {
            // [WHY] Not swallowed: the function states the failure as #error and CURI0048 reports it
            return new DeviceStackForm(
                HasForm: false,
                Signature: "",
                Source: "",
                ModuleBody: InternalErrorSite.CreateErrorSource(ex),
                Includes: null,
                Structs: null,
                ErrorSites: default,
                Failed: true,
                InternalError: InternalErrorSite.Create(context.TargetSymbol.Name, ex, plan.FailureNode,
                    plan.SemanticModel, methodDeclaration.Identifier.GetLocation()));
        }
    }

    /// <summary>
    /// The C++ text of a device function: its state machine form (<paramref name="stateMachine"/>), followed by its
    /// stack form (<paramref name="stackForm"/>) when the native path needs one. The state machine form is left out when
    /// no kernel runs it (<see cref="CpuModelChoice.OmitsStateMachineForm"/>).
    /// </summary>
    public static DeviceCppText ForDeviceFunction(NativeStackContext context, in MethodEmissionPlan plan,
        DeviceCppText stateMachine, in DeviceStackForm stackForm)
    {
        if (plan.Kind != MethodEmissionKind.SuspendingDeviceFunction ||
            !context.Models.BuildsCpuPaths ||
            context.TargetSymbol is not IMethodSymbol methodSymbol)
        {
            return stateMachine;
        }

        var omitsStateMachine = CpuModelChoice.OmitsStateMachineForm(
            methodSymbol, plan.Declaration, plan.SemanticModel, context.Models, CpuPath.Native);
        if (omitsStateMachine)
        {
            stateMachine = stateMachine with { Signature = "", Body = "" };
        }

        if (!NeedsStackForm(context, methodSymbol))
        {
            return stateMachine;
        }

        if (stackForm.NativeFallback != default)
        {
            return stateMachine with { NativeFallback = stackForm.NativeFallback };
        }

        if (stackForm.ModuleBody is not { Length: > 0 } body)
        {
            return stateMachine;
        }

        var includes = stateMachine.Includes;
        if (stackForm.Includes is not null)
        {
            includes = new HashSet<string>(includes);
            includes.UnionWith(stackForm.Includes);
        }

        var errorSites = !stackForm.ErrorSites.IsDefaultOrEmpty
            ? ErrorSiteTable.MergeSites(stateMachine.ErrorSites, stackForm.ErrorSites)
            : stateMachine.ErrorSites;

        return new DeviceCppText(
            omitsStateMachine
                ? stackForm.Signature
                : GeneratedText.AppendOnNewLine(stateMachine.Signature, stackForm.Signature),
            omitsStateMachine ? body : GeneratedText.AppendOnNewLine(stateMachine.Body, body),
            includes,
            errorSites);
    }

    private static bool NeedsStackForm(NativeStackContext context, IMethodSymbol function) =>
        CpuModelChoice.NeedsStackForm(function, context.SemanticModel.Compilation, context.Models, CpuPath.Native);

    private static StateMachineFallback CreateFallback(IMethodSymbol method, NativeStackObstacle obstacle) =>
        StateMachineReason.ForNative(obstacle) is { } reason
            ? new StateMachineFallback(KernelHostNames.GetMessageName(method), reason)
            : default;

    // // Curius: runs on the state machine under CuriusNativeBarrierModel=Stack, as its stack body could not be lowered:
    // <method>: <failure>
    // The reason of NativeStackObstacle.StackBodyLowering in the build output, as the managed stack model lists its
    // failures (ManagedStackPipeline); one line, without a backslash that would continue the comment
    internal static string StackBodyFailureComment(string reason)
    {
        using var writer = new SourceWriter();
        writer.Append("// Curius: runs on the state machine under CuriusNativeBarrierModel=Stack, ");
        writer.Append("as its stack body could not be lowered: ");
        for (var i = 0; i < reason.Length; i++)
        {
            var c = reason[i];
            if (c > 0x7E)
            {
                // The reason can name a user declaration, and the C++ source stays ASCII
                CppStringLiteral.AppendCodePointEscape(writer, reason, ref i);
            }
            else
            {
                writer.Append(c is '\r' or '\n' or '\\' ? ' ' : c);
            }
        }

        writer.AppendLine();
        return writer.ToString();
    }
}
