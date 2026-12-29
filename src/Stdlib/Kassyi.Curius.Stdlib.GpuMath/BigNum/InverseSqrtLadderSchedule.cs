using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// The levels of the precision-doubling ladder of the inverse square root for an operand of <c>h</c> words and
/// <c>m</c> margin words, first level first, with the shift that turns the last level into the result.
/// </summary>
internal sealed class InverseSqrtLadderSchedule
{
    private readonly InverseSqrtLadderLevel[] _levels;

    private InverseSqrtLadderSchedule(InverseSqrtLadderLevel[] levels, int outShift)
    {
        _levels = levels;
        OutShift = outShift;
    }

    /// <summary>The levels, first level (2 words) first, last level <c>p_F</c> words last.</summary>
    public ReadOnlySpan<InverseSqrtLadderLevel> Levels => _levels;

    /// <summary>The number of levels.</summary>
    public int LevelCount => _levels.Length;

    /// <summary>
    /// The shift <c>s = 32 p_F - 16 h - 32 m - 2</c> of the last level: the result is
    /// <c>x = floor(Y_F / 2^s)</c>. It is 30 for an even <c>h</c> and 14 for an odd one, more when the last level is
    /// widened to 3 words.
    /// </summary>
    public int OutShift { get; }

    /// <summary>
    /// Builds the levels for an operand of <paramref name="operandWords"/> words (<c>h</c>) and
    /// <paramref name="marginWords"/> margin words (<c>m</c>): the last level has
    /// <c>p_F = max(3, floor(h / 2) + m + 1)</c> words, each level below has <c>q = floor(p / 2) + 1</c> words down to
    /// 3, and the first has 2.
    /// </summary>
    /// <remarks>
    /// <c>q = floor(p / 2) + 1</c> is the smallest choice that keeps <c>64 q &gt;= 32 p + 32</c> and
    /// <c>p - q &lt;= dw - 1</c>, which the bound <c>D &lt; 2^(32 dw - 22)</c> needs; <c>ceil(p / 2)</c> is one word
    /// too few for an even <c>p</c>.
    /// </remarks>
    /// <param name="operandWords">The words <c>h</c> of the operand, at least 1.</param>
    /// <param name="marginWords">The margin words <c>m</c>, not negative.</param>
    /// <returns>The schedule.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="operandWords"/> is below 1 or
    /// <paramref name="marginWords"/> is negative.</exception>
    /// <exception cref="ArgumentException">The product <c>A_k * S</c> of the last level, <c>p_F + 1 + min(p_F + 1,
    /// h)</c> words, has more than <see cref="CooperativeMegaKernelLauncher.MaxProductWords"/> words. The parameter
    /// name is <paramref name="marginWords"/> when it is larger than <paramref name="operandWords"/>, else
    /// <paramref name="operandWords"/>.</exception>
    public static InverseSqrtLadderSchedule Build(int operandWords, int marginWords)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(operandWords, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(marginWords);

        // The widest product is A_k * S of the last level, p_F + 1 + min(p_F + 1, h) words; a mega-kernel transforms at
        // most MaxProductWords. Computed as long: p_F alone can approach int.MaxValue.
        var lastWordsWide = Math.Max(3L, operandWords / 2 + (long)marginWords + 1);
        var productWords = lastWordsWide + 1 + Math.Min(lastWordsWide + 1, operandWords);
        if (productWords > CooperativeMegaKernelLauncher.MaxProductWords)
        {
            throw new ArgumentException(
                $"The ladder of {operandWords} operand words and {marginWords} margin words has a product of "
                + $"{productWords} words, more than the {CooperativeMegaKernelLauncher.MaxProductWords} words of the "
                + "widest mega-kernel product.",
                marginWords > operandWords ? nameof(marginWords) : nameof(operandWords));
        }

        var lastWords = (int)lastWordsWide;

        // The words of each level, last level first; at most 33 for any int
        Span<int> words = stackalloc int[40];
        var count = 0;
        for (var p = lastWords; ; p = p / 2 + 1)
        {
            words[count++] = p;
            if (p == 2)
            {
                break;
            }
        }

        var lastLength = ProductLength(lastWords, operandWords);
        var levels = new InverseSqrtLadderLevel[count];
        for (var i = 0; i < count; i++)
        {
            var q = i == 0 ? 2 : levels[i - 1].P;
            levels[i] = CreateLevel(words[count - 1 - i], q, operandWords, lastLength);
        }

        ThrowIfLengthsDecrease(levels);
        return new InverseSqrtLadderSchedule(levels, 32 * lastWords - 16 * operandWords - 32 * marginWords - 2);
    }

    /// <summary>
    /// Throws when the transform length of a level is below the one of the level before it: the launcher splits the
    /// levels at the first one above a length, which is a split of the ladder only when the lengths never decrease.
    /// </summary>
    /// <param name="levels">The levels, first level first.</param>
    /// <exception cref="InvalidOperationException">A level has a shorter transform than the level before it.
    /// </exception>
    internal static void ThrowIfLengthsDecrease(ReadOnlySpan<InverseSqrtLadderLevel> levels)
    {
        for (var i = 1; i < levels.Length; i++)
        {
            if (levels[i].Length < levels[i - 1].Length)
            {
                throw new InvalidOperationException(
                    $"The transform length of ladder level {i} ({levels[i].Length}) is below the one before it "
                    + $"({levels[i - 1].Length}).");
            }
        }
    }

    // The row of the level of p words that takes Y_q of q words, in a ladder whose last level transforms lastLength
    private static InverseSqrtLadderLevel CreateLevel(int p, int q, int operandWords, int lastLength)
    {
        var a = Math.Min(p + 1, operandWords);
        var length = ProductLength(p, operandWords);
        return new InverseSqrtLadderLevel(
            P: p,
            Q: q,
            Dw: Math.Max(2, p - p / 2),
            AWords: a,
            AFirstWord: operandWords - a,
            SFirstWord: 2 * q - p - 1,
            Length: length,
            TwiddleShift: int.Log2(lastLength / length),
            OneBit: 32 * (p + a) + 28,
            DShiftBits: 32 * a + 28,
            DyShiftBits: 32 * q + 1);
    }

    // The transform length for the product A_k * S of a level of p words: p + 1 + min(p + 1, h) words
    private static int ProductLength(int p, int operandWords) =>
        CooperativeMegaKernelLauncher.TransformLengthFor32(p + 1 + Math.Min(p + 1, operandWords));
}
