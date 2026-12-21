using Kassyi.Curius.Compiler.Ir;

namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>
/// Which parameters of the method being written the C++ signature declares as pointers, which the writer reads as
/// <c>(*name)</c>. The caller makes it for the form it writes; the writer only reads it.
/// </summary>
internal sealed class IrCppParameterPointers
{
    private readonly IMethodSymbol? _owner;
    private readonly Dictionary<IrVariable, bool>? _pointers;

    private IrCppParameterPointers(IMethodSymbol? owner, Dictionary<IrVariable, bool>? pointers)
    {
        _owner = owner;
        _pointers = pointers;
    }

    /// <summary>
    /// Every parameter passed by reference is a pointer: the rule of a device function, for a caller that has no plan
    /// of the parameters of a kernel.
    /// </summary>
    public static IrCppParameterPointers ByRefKind { get; } = new(null, null);

    /// <summary>
    /// The parameters of <paramref name="owner"/> with whether each is a pointer; a parameter of any other method
    /// follows <see cref="ByRefKind"/>.
    /// </summary>
    public static IrCppParameterPointers Of(IMethodSymbol owner, Dictionary<IrVariable, bool> pointers) =>
        new(owner, pointers);

    /// <summary>Whether <paramref name="parameter"/> is read through a pointer.</summary>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="parameter"/> is not a parameter, or it is a parameter of the owner that the table does not hold.
    /// </exception>
    public bool IsPointer(IrVariable parameter)
    {
        if (parameter.Kind != IrVariableKind.Parameter)
        {
            throw new InvalidOperationException("Only a parameter is read through the table of pointers.");
        }

        if (_pointers is not null && _pointers.TryGetValue(parameter, out var pointer))
        {
            return pointer;
        }

        // [WHY] A parameter of the owner missing from the table would be guessed from its RefKind, which is wrong for
        // a kernel; fail instead
        if (_owner is not null && parameter.Symbol is IParameterSymbol { ContainingSymbol: { } container } &&
            SymbolEqualityComparer.Default.Equals(container, _owner))
        {
            throw new InvalidOperationException("The table of pointers has no entry for a parameter of its method.");
        }

        return parameter.RefKind != RefKind.None;
    }
}
