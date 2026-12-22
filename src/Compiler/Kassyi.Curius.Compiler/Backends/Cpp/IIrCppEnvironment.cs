namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>
/// The host environment contract through which the C++ IR writer emits types, tracks used structs, writes C++, and
/// advances method-scoped counters without accessing the legacy compiler layers directly.
/// </summary>
internal interface IIrCppEnvironment
{
    /// <summary>The route profile currently being emitted.</summary>
    CppBodyProfile Profile { get; }

    /// <summary>The active output writer for the current body.</summary>
    SourceWriter Writer { get; }

    /// <summary>Writes the C++ spelling of <paramref name="type"/> and registers any used struct.</summary>
    void AppendType(ITypeSymbol? type);

    /// <summary>Registers <paramref name="type"/> as a used struct without writing it (for deduced locals).</summary>
    void RegisterUsedType(ITypeSymbol? type);

    /// <summary>
    /// Advances the method counter <paramref name="counter"/> by <paramref name="count"/> and returns the updated
    /// value.
    /// </summary>
    int Advance(IrCppCounter counter, int count = 1);

    /// <summary>
    /// Writes the receiver of the method: <c>(*__curius_this)</c> in an instance device function,
    /// <c>__curius_self</c> in a lowered constructor, <c>(*this)</c> in a member function.
    /// </summary>
    void AppendThis();

    /// <summary>
    /// Whether a member of the receiver read without <c>this.</c> is written after the receiver; false in a member
    /// function, where C++ finds the member by itself.
    /// </summary>
    bool QualifiesImplicitThis { get; }
}
