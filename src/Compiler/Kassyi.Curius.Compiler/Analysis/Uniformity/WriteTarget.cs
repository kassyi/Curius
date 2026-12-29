namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>What a write to one target changes, for <see cref="UniformityAnalysis"/>.</summary>
/// <param name="Symbols">
/// The locals, parameters and struct types (<c>this</c>) whose variance the write changes: the variable the target names,
/// the variables a ref local or a ref conditional refers to, the roots of the by-reference arguments of a call that
/// returns by reference.
/// </param>
/// <param name="Strong">
/// Whether the write replaces the variance of the one symbol (it is certain to write it, and all of it), and does not
/// only add to it.
/// </param>
/// <param name="Unresolved">
/// Whether the target is a form the analysis cannot follow (a pointer, an unlisted operation): the write may reach any
/// local or parameter whose address the method takes (<see cref="UniformityValues.AddressExposed"/>).
/// </param>
/// <param name="ContextSymbols">
/// What the target names only through the context parameter of a <c>Gpu.ForUnroll</c> body: the variables that the call
/// passes for it. The write adds to them (see <see cref="UniformitySolver.Solve"/>).
/// </param>
/// <param name="ContextUnresolved">
/// Whether that context is bound to a form the analysis cannot follow, as <paramref name="Unresolved"/> says for the
/// target itself.
/// </param>
internal readonly record struct WriteTarget(ImmutableArray<ISymbol> Symbols, bool Strong, bool Unresolved,
    ImmutableArray<ISymbol> ContextSymbols, bool ContextUnresolved);
