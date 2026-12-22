namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>
/// Resolves the C++ identifiers of user-declared symbols for the IR body naming plan, implemented outside the C++
/// backend folder until global C++ naming moves out of the syntax transpiler.
/// </summary>
internal interface IIrCppNameSource
{
    /// <summary>
    /// The C++ name the legacy route gives to the local or parameter <paramref name="symbol"/> declared in
    /// <paramref name="region"/>.
    /// </summary>
    string LocalName(ISymbol symbol, string name, ITranspilerDialect dialect, int region);

    /// <summary>
    /// The C++ name of the field or property <paramref name="member"/> read after a receiver, as the syntax route
    /// writes it after the dot. <paramref name="receiverType"/> is <see langword="null"/> for a member read without a
    /// receiver in the source (an implicit <c>this</c>): the dialect does not map those names.
    /// </summary>
    string MemberName(ISymbol member, ITypeSymbol? receiverType, ITranspilerDialect dialect);
}
