namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The first levels of the precision-doubling ladder of the inverse square root run on the host in
/// <see cref="BigInteger"/>: the same recurrence as <see cref="GpuBigIntSqrtKernels.InverseSqrtLadderMegaKernel"/>, so
/// that the <c>Y</c> of every level is bit for bit the one of the device.
/// </summary>
/// <remarks>
/// The levels are short (at most 512 points, 255 words), where a level of the kernel takes 26 microseconds however
/// short it is, because its 15 phases wait for one another; <see cref="BigInteger"/> multiplies such numbers in less
/// time than that. A level takes <c>Y_q</c> of <c>q</c> words to <c>Y'</c> of <c>p</c> words:
/// <c>S = floor(Y_q^2 / 2^(32 SFirstWord))</c>, <c>A_k = floor(X_top / 2^(32 (AFirstWord - topFirstWord)))</c>,
/// <c>R = 2^OneBit - A_k * S</c>, <c>D = floor(R / 2^DShiftBits)</c> and
/// <c>Y' = Y_q * 2^(32 (p - q)) + floor(Y_q * D / 2^DyShiftBits) - 1</c>.
/// </remarks>
internal static class InverseSqrtLadderHostLevels
{
    /// <summary>
    /// The <c>Y</c> after the levels and whether the check of a level's residual found one out of range.
    /// </summary>
    /// <param name="Y">The <c>Y</c> of the last level run, or the seed when no level ran.</param>
    /// <param name="ResidualOutOfRange">Whether a checked level had a residual <c>R</c> that is negative or too wide
    /// for <c>D</c> to keep 22 bits to spare, as the check of the kernel reports it.</param>
    internal readonly record struct Outcome(BigInteger Y, bool ResidualOutOfRange);

    /// <summary>
    /// Runs the levels <c>0 .. levelEnd - 1</c> of <paramref name="schedule"/> from <paramref name="seed"/> on the top
    /// words of the operand.
    /// </summary>
    /// <param name="schedule">The levels.</param>
    /// <param name="seed">The first <c>Y</c> of two words.</param>
    /// <param name="topWords">The top words of the operand <c>X</c>, lowest word first, at least the
    /// <c>AWords</c> of the deepest level run.</param>
    /// <param name="levelEnd">The number of levels to run, from 0 to the level count.</param>
    /// <param name="checksResidual">Whether to check the residual of every level.</param>
    /// <param name="trace">The words that receive the seed and then the <c>Y</c> of every level one after the other, as
    /// the trace of the kernel; empty to record nothing, else at least <c>2 + sum of the words of the levels</c>.
    /// </param>
    /// <returns>The <c>Y</c> of the last level and the result of the check.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="levelEnd"/> is outside <c>0 .. level count</c>.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="topWords"/> lacks a word that a level reads, or
    /// <paramref name="trace"/> is shorter than the levels need.</exception>
    public static Outcome Run(
        InverseSqrtLadderSchedule schedule,
        BigInteger seed,
        ReadOnlySpan<uint> topWords,
        int levelEnd,
        bool checksResidual,
        Span<uint> trace)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(levelEnd);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(levelEnd, schedule.LevelCount);
        if (!trace.IsEmpty)
        {
            seed.WriteLimbs(trace[..2]);
        }

        if (levelEnd == 0)
        {
            return new Outcome(seed, false);
        }

        var topFirstWord = TopFirstWord(schedule, topWords.Length, levelEnd);
        var top = BigIntExtensions.ToBigInteger(topWords);
        var y = seed;
        var outOfRange = false;
        var traceOffset = 2;
        for (var i = 0; i < levelEnd; i++)
        {
            var row = schedule.Levels[i];
            y = RunLevel(row, y, top, topFirstWord, checksResidual, ref outOfRange);
            if (!trace.IsEmpty)
            {
                y.WriteLimbs(trace.Slice(traceOffset, row.P));
                traceOffset += row.P;
            }
        }

        return new Outcome(y, outOfRange);
    }

    /// <summary>
    /// The words of the operand that the first <paramref name="levelEnd"/> levels read: the <c>AWords</c> of the
    /// deepest one, which is the widest.
    /// </summary>
    /// <param name="schedule">The levels.</param>
    /// <param name="levelEnd">The number of levels run on the host.</param>
    /// <returns>The words, 0 when no level runs on the host.</returns>
    public static int TopWordCount(InverseSqrtLadderSchedule schedule, int levelEnd) =>
        levelEnd == 0 ? 0 : schedule.Levels[levelEnd - 1].AWords;

    // The index of the first word of the operand that the top words hold. A_k is the words of X from AFirstWord up: the
    // deepest level starts the lowest, so it decides the words needed.
    private static int TopFirstWord(InverseSqrtLadderSchedule schedule, int topWordCount, int levelEnd)
    {
        var levels = schedule.Levels;
        var operandWords = levels[0].AFirstWord + levels[0].AWords;
        var topFirstWord = operandWords - topWordCount;
        if (topFirstWord > levels[levelEnd - 1].AFirstWord)
        {
            throw new ArgumentException(
                $"The top {topWordCount} words of an operand of {operandWords} words lack the word "
                + $"{levels[levelEnd - 1].AFirstWord} that level {levelEnd - 1} reads.",
                "topWords");
        }

        return topFirstWord;
    }

    // One level: Y' from Y_q, and whether a checked residual was out of range (set, never cleared)
    private static BigInteger RunLevel(
        in InverseSqrtLadderLevel row, BigInteger y, BigInteger top, int topFirstWord, bool checksResidual,
        ref bool outOfRange)
    {
        var square = (y * y) >> (32 * row.SFirstWord);
        var aK = top >> (32 * (row.AFirstWord - topFirstWord));
        var residual = (BigInteger.One << row.OneBit) - aK * square;
        if (checksResidual && IsOutOfRange(residual, row))
        {
            outOfRange = true;
        }

        var d = residual >> row.DShiftBits;
        return (y << (32 * (row.P - row.Q))) + ((y * d) >> row.DyShiftBits) - 1;
    }

    // The check of ReportLadderResidualOutOfRange on the value: R is never negative (a negative R sets the top words of
    // the device number) and D = floor(R / 2^DShiftBits) keeps 22 bits to spare in its dw words, that is
    // R < 2^(32 (aWords + dw) + 6)
    private static bool IsOutOfRange(BigInteger residual, in InverseSqrtLadderLevel row) =>
        residual.Sign < 0 || residual >= BigInteger.One << (32 * (row.AWords + row.Dw) + 6);
}
