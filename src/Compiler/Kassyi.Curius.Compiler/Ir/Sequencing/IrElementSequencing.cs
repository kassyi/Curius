using Kassyi.Curius.Compiler.Ir.Classifying;
using Kassyi.Curius.Compiler.Ir.Decisions;
using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Ir.Sequencing;

/// <summary>
/// The sequence of an array element read through its null check (<c>__curius_array_at</c>, a call that leaves the order
/// of its arguments unspecified) when the array and the index interfere: both into deduced temporaries, the array
/// first, as <see cref="ArrayNullCheck.TryAppendCheckedElement"/> writes it.
/// </summary>
/// <remarks>
/// The initializer of the index is the index as written; a writer wraps it in the overflow check of a
/// <see langword="ulong"/> index when <see cref="IrElementDecision.IndexNeedsOverflowCheck"/> says so. An element
/// without a check is written <c>E1[E2]</c>, which C++17 sequences; MSVC does not for a member <c>operator[]</c>, so it
/// is sequenced as well when the index binds the ref variable that holds the array to another one.
/// </remarks>
internal static class IrElementSequencing
{
    /// <summary>The plan of <paramref name="element"/>, from its operands before they are rewritten.</summary>
    public static IrSequencePlan Plan(IrElementReference element, IrSequenceContext context)
    {
        var decided = element.Decided;
        var compilation = context.Compilation;
        var receiver = IrEffects.Of(element.Receiver, compilation, IrTrapReading.Decided);
        var index = IrEffects.Of(element.Index, compilation, IrTrapReading.Decided)
            .WithThrow(decided.IndexNeedsOverflowCheck);
        if (decided.Check != IrElementCheck.NullChecked && !receiver.IsReboundBy(index))
        {
            return IrSequencePlan.None;
        }

        return IrSequenceGate.MustSequence(receiver, index)
            ? IrSequencePlan.All(IrSequenceTempKind.Value, IrSequenceTempKind.Value)
            : IrSequencePlan.None;
    }

    /// <summary>The sequence of <paramref name="element"/> over its rewritten array and index.</summary>
    public static IrSequence Apply(IrElementReference element, IrExpression receiver, IrExpression index)
    {
        var builder = new IrSequenceBuilder();
        var newReceiver = builder.SpillValue(receiver);
        var newIndex = builder.SpillValue(index);
        return builder.Build(element.Update(newReceiver, newIndex), element);
    }
}
