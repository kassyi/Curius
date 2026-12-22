namespace Kassyi.Curius.Compiler.Ir;

/// <summary>Who owns an <see cref="IrLabel"/>.</summary>
internal enum IrLabelKind
{
    /// <summary>A label the user wrote (<c>L:</c>), owned by an <see cref="Statements.IrLabeledStatement"/>.</summary>
    User,

    /// <summary>The place a <see langword="continue"/> of a loop goes to, owned by the loop.</summary>
    Continue,

    /// <summary>
    /// The place after a loop, where a <see langword="break"/> of the loop goes to, owned by the loop.
    /// </summary>
    Exit
}
