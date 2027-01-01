namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>
/// Whether the value of an expression is used where it is written. It is passed down as an argument and never kept as
/// state of the writer: the use of a statement would then leak into the operands of its expression.
/// </summary>
internal enum IrCppUse
{
    /// <summary>What holds the expression reads its value.</summary>
    Used,

    /// <summary>The expression is a statement: nothing reads its value.</summary>
    Discarded
}
