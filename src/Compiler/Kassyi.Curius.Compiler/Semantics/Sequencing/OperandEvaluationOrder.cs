namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Decides which operands of a C# form interfere in C# evaluation order (C# spec §12.4.1, §12.6.2.3) and therefore
/// must be evaluated into temporaries before the C++ form (#608).
/// </summary>
internal static class OperandEvaluationOrder
{
    /// <summary>
    /// The index of the last operand that must be evaluated into a temporary, or -1 when no two operands interfere.
    /// <paramref name="operands"/> are in the C# order of evaluation.
    /// </summary>
    public static int LastSpilledOperand(ReadOnlySpan<ExpressionEffects> operands)
    {
        for (var j = operands.Length - 1; j > 0; j--)
        {
            for (var i = 0; i < j; i++)
            {
                if (operands[i].InterferesWith(operands[j]))
                {
                    return j;
                }
            }
        }

        return -1;
    }

    /// <summary>
    /// The index of the last operand that must be evaluated into a temporary, or -1 when none must: as
    /// <see cref="LastSpilledOperand"/>, and two operands that each run a check the emitted C++ writes
    /// (<see cref="ExpressionEffects.CheckInterferesWith"/>) keep the C# order as well, since C# throws the exception of
    /// the earlier one. <paramref name="operands"/> are in the C# order of evaluation.
    /// </summary>
    public static int LastSequencedOperand(ReadOnlySpan<ExpressionEffects> operands)
    {
        for (var j = operands.Length - 1; j > 0; j--)
        {
            for (var i = 0; i < j; i++)
            {
                if (operands[i].InterferesWith(operands[j]) || operands[i].CheckInterferesWith(operands[j]))
                {
                    return j;
                }
            }
        }

        return -1;
    }

    /// <summary>
    /// Whether the operands of a call must be evaluated before it, in the C# order: two of them interfere
    /// (<see cref="LastSpilledOperand"/>), or their checks do
    /// (<see cref="ExpressionEffects.ArgumentCheckInterferesWith"/>). <paramref name="operands"/> are the receiver that
    /// C++ passes as an argument, if any, and the arguments, in the C# order of evaluation.
    /// </summary>
    /// <param name="operands">The effects of the operands.</param>
    /// <param name="receiver">
    /// The effects of a receiver that stays in the call, which C# evaluates before the arguments: the arguments would
    /// move in front of it, so they stay when one of them interferes with it. The order of two checks is no reason to
    /// move them in front of a check of the receiver either.
    /// </param>
    public static bool MustSequenceArguments(ReadOnlySpan<ExpressionEffects> operands, ExpressionEffects? receiver)
    {
        var last = LastSpilledOperand(operands);
        if (last >= 0)
        {
            return receiver is not { } location || !InterferesWithAny(location, operands.Slice(0, last + 1), false);
        }

        return HasTwoChecks(operands) && (receiver is not { } checkedLocation ||
                                          !InterferesWithAny(checkedLocation, operands, true));
    }

    /// <summary>
    /// Whether <paramref name="operands"/> need a sequence that would run the check of one of them before a check of
    /// <paramref name="receiver"/>, which C# evaluates first: the receiver has to be the first operand of the sequence.
    /// Not when an operand interferes with the receiver in another way (<see cref="InterferesWithAny"/>).
    /// </summary>
    public static bool MustSequenceReceiverCheck(ReadOnlySpan<ExpressionEffects> operands,
        in ExpressionEffects receiver) =>
        MustSequenceArguments(operands, receiver: null) &&
        !InterferesWithAny(receiver, operands, withChecks: false) &&
        InterferesWithAny(receiver, operands, withChecks: true);

    /// <summary>
    /// Whether <paramref name="receiver"/>, evaluated before <paramref name="operands"/>, interferes with one of them
    /// that a sequence would move, by its checks too when <paramref name="withChecks"/> is set.
    /// </summary>
    public static bool InterferesWithAny(in ExpressionEffects receiver, ReadOnlySpan<ExpressionEffects> operands,
        bool withChecks)
    {
        foreach (ref readonly var operand in operands)
        {
            if (!operand.IsEmpty && (receiver.InterferesWith(operand) ||
                                     (withChecks && receiver.ArgumentCheckInterferesWith(operand))))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasTwoChecks(ReadOnlySpan<ExpressionEffects> operands)
    {
        for (var j = operands.Length - 1; j > 0; j--)
        {
            for (var i = 0; i < j; i++)
            {
                if (operands[i].ArgumentCheckInterferesWith(operands[j]))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
