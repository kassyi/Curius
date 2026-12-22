namespace Kassyi.Curius.Compiler.Analysis.Checks;

/// <summary>
/// What the divisor check of an integer <c>x / y</c> or <c>x % y</c> does (<see cref="DivisionCheckRule"/>).
/// </summary>
internal enum DivisionCheck : byte
{
    /// <summary>
    /// The C++ operator: the divisor cannot be 0, nor -1 against a dividend that may be the minimum of a signed type.
    /// </summary>
    None,

    /// <summary>
    /// The Prelude function: <see cref="DivideByZeroException"/> when the divisor is 0; for a signed type in an
    /// unchecked context every build gives the GPU result of <c>MinValue / -1</c> (MinValue) and
    /// <c>MinValue % -1</c> (0).
    /// </summary>
    Divisor,

    /// <summary>
    /// A signed division in a checked context whose divisor cannot be 0 but may be -1 against the minimum of the type:
    /// <see cref="OverflowException"/> for <c>MinValue / -1</c> and <c>MinValue % -1</c> (C# spec §12.10.3).
    /// </summary>
    Overflow,

    /// <summary>
    /// A signed division in a checked context whose divisor may be 0, and may be -1 against the minimum of the type:
    /// <see cref="DivideByZeroException"/> for a divisor of 0, <see cref="OverflowException"/> for
    /// <c>MinValue / -1</c> and <c>MinValue % -1</c>.
    /// </summary>
    DivisorAndOverflow
}
