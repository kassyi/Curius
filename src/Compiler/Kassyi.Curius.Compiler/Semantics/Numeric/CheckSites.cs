namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The places (error sites) that a Prelude integer function takes as its last arguments, in this order: the check of a
/// divisor of 0, then the check of an overflow (<see cref="IntegerSemantics.GetErrorSites"/>).
/// </summary>
[Flags]
internal enum CheckSites : byte
{
    /// <summary>The function reports nothing.</summary>
    None = 0,

    /// <summary>The divisor check (<see cref="DivisorCheck"/>): <see cref="DivideByZeroException"/>.</summary>
    DivideByZero = 1,

    /// <summary>The overflow check (<see cref="OverflowCheck"/>): <see cref="OverflowException"/>.</summary>
    Overflow = 2
}
