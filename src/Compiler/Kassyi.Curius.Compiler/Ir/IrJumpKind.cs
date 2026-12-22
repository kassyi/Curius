namespace Kassyi.Curius.Compiler.Ir;

/// <summary>What a <see cref="Statements.IrJump"/> is written as; it follows from the kind of its target.</summary>
internal enum IrJumpKind
{
    /// <summary><see langword="break"/>: to the exit label of the nearest enclosing loop.</summary>
    Break,

    /// <summary><see langword="continue"/>: to the continue label of the nearest enclosing loop.</summary>
    Continue,

    /// <summary><see langword="goto"/>: to a label the user wrote.</summary>
    GoTo
}
