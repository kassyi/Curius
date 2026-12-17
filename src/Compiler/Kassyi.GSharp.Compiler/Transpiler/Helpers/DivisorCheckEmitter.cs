using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// The places that the integer Prelude functions report a failing check at, planned for the syntax transpiler: the divisor
/// check of a division (<see cref="DivisorCheck"/>) and the overflow check of checked arithmetic
/// (<see cref="OverflowCheck"/>).
/// </summary>
internal static class DivisorCheckEmitter
{
    /// <summary>
    /// The places of the division, compound assignment or checked operation <paramref name="node"/> that
    /// <paramref name="helper"/> takes, in the order it takes them (<see cref="IntegerSemantics.GetErrorSites"/>); both
    /// <see langword="null"/> for any other helper and for none.
    /// </summary>
    public static (NullCheckSite? First, NullCheckSite? Second) PlanSites(string? helper, ExpressionSyntax node,
        ref TranspileContext context)
    {
        var sites = helper == null ? CheckSites.None : IntegerSemantics.GetErrorSites(helper);
        NullCheckSite? zero = (sites & CheckSites.DivideByZero) != 0
            ? ArrayNullCheckEmitter.PlanSite(node, null, DivisorCheck.Message, DivisorCheck.TrapKind, ref context)
            : null;
        NullCheckSite? overflow = (sites & CheckSites.Overflow) != 0 ? PlanOverflowSite(node, ref context) : null;
        return zero is null ? (overflow, null) : (zero, overflow);
    }

    /// <summary>The place of the overflow check of the checked operation or conversion <paramref name="node"/>.</summary>
    public static NullCheckSite PlanOverflowSite(ExpressionSyntax node, ref TranspileContext context) =>
        ArrayNullCheckEmitter.PlanSite(node, null, OverflowCheck.Message, OverflowCheck.TrapKind, ref context);
}
