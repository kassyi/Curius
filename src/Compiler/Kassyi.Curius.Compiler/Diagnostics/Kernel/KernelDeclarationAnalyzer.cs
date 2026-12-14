using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel;

/// <summary>
/// Reports a <c>[GpuKernel]</c> on a declaration that cannot have a launcher (CURI0111), and a kernel parameter whose
/// type has no device representation (CURI0112).
/// </summary>
/// <remarks>
/// The generator leaves the same kernels out with <see cref="KernelDeclaration.IsLaunchable"/>, so the generated C#
/// stays valid while this analyzer reports why. Lambdas and local functions are not declared symbols, so they are
/// found through their operations.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class KernelDeclarationAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
        CuriusDiagnostics.KernelDeclarationNotSupported,
        CuriusDiagnostics.KernelParameterHasNoDeviceRepresentation);

    public override void Initialize(AnalysisContext context)
    {
        // A kernel in code that another generator or a tool writes gets no launcher either; Curius's own output declares
        // none
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeMethod, SymbolKind.Method);
        context.RegisterOperationAction(AnalyzeFunction, OperationKind.AnonymousFunction, OperationKind.LocalFunction);
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context) =>
        Analyze((IMethodSymbol)context.Symbol, context.Compilation, context.ReportDiagnostic,
            context.CancellationToken);

    private static void AnalyzeFunction(OperationAnalysisContext context)
    {
        var function = context.Operation switch
        {
            IAnonymousFunctionOperation lambda => lambda.Symbol,
            ILocalFunctionOperation local => local.Symbol,
            _ => null
        };
        if (function is not null)
        {
            Analyze(function, context.Compilation, context.ReportDiagnostic, context.CancellationToken);
        }
    }

    private static void Analyze(IMethodSymbol method, Compilation compilation, Action<Diagnostic> report,
        CancellationToken cancellationToken)
    {
        // A finalizer is reported by GpuFinalizerRule (CURI0003); the implementing part of a partial method shares its
        // attributes with the defining part, which is analyzed
        if (method.MethodKind == MethodKind.Destructor || method.PartialDefinitionPart is not null ||
            method.Locations.Length == 0 || CuriusGeneratedTrees.IsOwnOutput(method.Locations[0].SourceTree) ||
            method.GetAttribute(KnownAttributes.GpuKernel) is not { } attribute)
        {
            return;
        }

        var placement = KernelDeclaration.GetPlacement(method, compilation, cancellationToken);
        if (placement != KernelPlacement.Allowed)
        {
            report.ReportDiagnostic(
                CuriusDiagnostics.KernelDeclarationNotSupported,
                attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation() ??
                (method.Locations.Length > 0 ? method.Locations[0] : Location.None),
                KernelDeclaration.Describe(placement, method));
            return;
        }

        foreach (var parameter in method.Parameters)
        {
            if (KernelDeclaration.FindManagedReference(parameter.Type) is { } reference &&
                GpuCodeConstraints.GetRuntimeOnlyTypeName(reference) is null &&
                parameter.TryGetDeclaringSyntax<ParameterSyntax>(out var syntax))
            {
                report.ReportDiagnostic(
                    CuriusDiagnostics.KernelParameterHasNoDeviceRepresentation,
                    syntax,
                    parameter.Name,
                    $"kernel '{method.ContainingType.Name}.{method.Name}'",
                    IteratorTypeResolver.FormatType(parameter.Type));
            }
        }
    }
}
