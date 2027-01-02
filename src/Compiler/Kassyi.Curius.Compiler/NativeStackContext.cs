using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler;

/// <summary>
/// The context of a <c>[GpuKernel]</c> or <c>[GpuDeviceFunction]</c> method together with what the project asks of the
/// CPU paths and whether the assembly exports its device code
/// (<see cref="GeneratorConfig.ExportDeviceCode"/>), as the translation steps take them.
/// </summary>
internal readonly struct NativeStackContext(
    GeneratorAttributeSyntaxContext syntax,
    CpuBarrierModels models,
    bool exportsDeviceCode = false)
{
    // The method as the compiler translates it, with its deconstructing assignments opened
    private readonly (SyntaxNode Node, SemanticModel Model) _opened =
        OpenedSources.Map(syntax.TargetNode, syntax.SemanticModel);

    /// <summary>What the project asks of the CPU paths, which <see cref="Analysis.CpuModelChoice"/> reads.</summary>
    public CpuBarrierModels Models { get; } = models;

    /// <summary>
    /// Whether the assembly exports its device code records (<see cref="GeneratorConfig.ExportDeviceCode"/>),
    /// so suspending device functions also translate their native stack form for the record.
    /// </summary>
    public bool ExportsDeviceCode { get; } = exportsDeviceCode;

    public SyntaxNode TargetNode => _opened.Node;

    public ISymbol TargetSymbol => _opened.Model == syntax.SemanticModel
        ? syntax.TargetSymbol
        : _opened.Model.GetDeclaredSymbol(_opened.Node) ?? syntax.TargetSymbol;

    public SemanticModel SemanticModel => _opened.Model;
}
