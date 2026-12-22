namespace Kassyi.Curius.Compiler.Ir;

/// <summary>
/// How the iteration variable of a <see cref="Statements.IrForEach"/> holds an element; it always has the element
/// type, since a loop that converts the element stays opaque.
/// </summary>
internal enum IrForEachElement
{
    /// <summary>A copy of the element (<c>foreach (var e in c)</c>).</summary>
    Value,

    /// <summary>A reference to the element (<c>foreach (ref var e in c)</c>).</summary>
    Ref,

    /// <summary>A read-only reference to the element (<c>foreach (ref readonly var e in c)</c>).</summary>
    RefReadOnly
}
