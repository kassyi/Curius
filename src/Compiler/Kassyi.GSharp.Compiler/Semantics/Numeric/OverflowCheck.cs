namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The place that the overflow check of an integer operation in a checked context reports (#2265): the Prelude functions
/// of <c>CheckedArithmetic.hpp</c> that <see cref="IntegerSemantics.GetErrorSites"/> names take it as their last
/// argument, a site of the kernel's error site table or, in a device function, a message that names the place, as
/// <see cref="DivisorCheck"/> does for a divisor.
/// </summary>
internal static class OverflowCheck
{
    /// <summary>The text of the error, as .NET words the <see cref="OverflowException"/> of checked arithmetic.</summary>
    public const string Message = "Arithmetic operation resulted in an overflow.";

    /// <summary>The trap kind of the site ID, which tells the site apart from another trap at the same place.</summary>
    internal const string TrapKind = "Overflow";
}
