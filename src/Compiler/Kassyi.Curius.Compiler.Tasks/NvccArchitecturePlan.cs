namespace Kassyi.Curius.Compiler.Tasks;

/// <summary>
/// The <c>-gencode</c> options that the <c>CuriusTargetArchitectures</c> entries stand for, and the entries that are
/// not a form nvcc accepts.
/// </summary>
internal sealed record NvccArchitecturePlan(IReadOnlyList<NvccGencode> Gencodes, IReadOnlyList<string> InvalidEntries);
