using Kassyi.Curius.Compiler.Backends.Cpp.Support;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Compiler.Ir.Decisions;
using Kassyi.Curius.Compiler.Ir.Sequencing;

namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>
/// Per-route lowering of an <see cref="IrBodyFront"/>: evaluates the scan under the profile's split policy, runs
/// <see cref="IrDecisions"/> and <see cref="IrSequencer"/>, verifies invariants, and checks <see cref="IrCppSupport"/>.
/// </summary>
internal static class IrBodyLowering
{
    /// <summary>
    /// The IR body of <paramref name="front"/> for the route of <paramref name="profile"/>, or why it has none.
    /// </summary>
    /// <exception cref="InvalidOperationException">The decided or the sequenced body breaks an invariant.</exception>
    public static IrBodyResult TryLower(IrBodyFront front, CppBodyProfile profile,
        CancellationToken cancellationToken) =>
        TryLower(front, profile, IrDecisions.Decide, cancellationToken);

    internal static IrBodyResult TryLower(IrBodyFront front, CppBodyProfile profile,
        Func<IrMethod, IrDecisionContext, IrMethod> decide, CancellationToken cancellationToken)
    {
        if (IrBodyStages.TryDecide(front, profile.Splits, profile.Dialect, decide, out var reason,
                out var detail) is not { } decidedBody)
        {
            return IrBodyResult.Ineligible(profile.Route, reason, detail);
        }

        var (decided, context) = decidedBody;
        var sequenced = IrBodyStages.Sequence(decided, context);

        ImmutableArray<IrSupportKey> unsupported;
        using (IrBodyProbe.Measure(IrBodyStage.Support))
        {
            unsupported = IrCppSupport.Check(sequenced, profile);
            // [WHY] checked(x) and unchecked(x) are written as (x) by the syntax route; the method stays on it
            if (CheckedExpressionFinder.Contains(sequenced, front.Compilation))
            {
                unsupported = unsupported.Add(new IrSupportKey(profile.Route, nameof(CheckedExpressionSyntax),
                    "CheckedExpression"));
            }
        }

        return unsupported.IsEmpty
            ? IrBodyResult.Eligible(profile.Route, new IrBody(front, profile, decided, sequenced, context))
            : new IrBodyResult(profile.Route, null, IrBodyIneligibility.UnsupportedForm, unsupported[0].ToString(),
                unsupported);
    }
}
