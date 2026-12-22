using Kassyi.Curius.Compiler.Aot;
using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler;

// The generator's own failures (CURI0048): the exceptions that stopped the transpilation of a kernel or a device function,
// reported at the node that failed, and the ones that stopped an output step. The analyzers report the user's errors; a
// construct the transpiler could not emit is stated in the generated output as #error
internal static class InternalErrorReports
{
    // [WHY] The device functions are listed when the module has kernels, and also for an assembly without kernels that
    // exports its device code: its consumers would otherwise only see CURI0088 for a function that has no record
    internal static EquatableArray<InternalErrorSite> Collect(ImmutableArray<TranspiledKernelResult> kernels,
        ImmutableArray<TranspiledDeviceMethodResult> deviceMethods, GeneratorConfig config)
    {
        var sites = ImmutableArray.CreateBuilder<InternalErrorSite>();
        kernels
            .AsStackEnumerable()
            .Select(static kernel => kernel.InternalError)
            .OfType<InternalErrorSite>()
            .AddTo(sites);

        if (kernels.Length > 0 || config.ExportDeviceCode)
        {
            NativeModuleAssembler.GetDistinctDeviceMethods(deviceMethods)
                .AsStackEnumerable()
                .Select(static method => method.InternalError)
                .OfType<InternalErrorSite>()
                .AddTo(sites);
        }

        return sites.ToImmutable().AsEquatableArray();
    }

    internal static void Report(SourceProductionContext context, EquatableArray<InternalErrorSite> sites,
        Compilation compilation)
    {
        foreach (var site in sites)
        {
            context.ReportDiagnostic(site.CreateDiagnostic(compilation));
        }
    }

    // [WHY] A failure of an output step is reported once, at no place: the models of the kernels hold no positions (a
    // position in each of them would run every output step again for an edit above them), so the class is the name
    internal static void ReportEmission(SourceProductionContext context, string className, Exception exception) =>
        context.ReportDiagnostic(Diagnostic.Create(CuriusDiagnostics.InternalCompilerError, Location.None, className,
            InternalErrorSite.Describe(exception)));
}
