namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>How the C++ writer spells the receiver of a member that the source reads without <c>this.</c>.</summary>
internal enum IrCppImplicitThis
{
    /// <summary>A member function: the member name alone, which C++ finds by itself.</summary>
    Omitted,

    /// <summary>
    /// An instance device function or a lowered constructor: the receiver the environment writes
    /// (<see cref="IIrCppEnvironment.AppendThis"/>), then a dot and the member name.
    /// </summary>
    Written
}
