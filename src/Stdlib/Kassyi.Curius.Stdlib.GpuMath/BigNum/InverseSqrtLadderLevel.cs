namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>
/// One level of the precision-doubling ladder of the inverse square root: the sizes and shifts that the level
/// <c>p</c> needs, all derived from the operand words <c>h</c> and the margin words <c>m</c> by
/// <see cref="InverseSqrtLadderSchedule.Build"/>.
/// </summary>
/// <remarks>
/// The operand <c>X</c> has <c>h</c> words with <c>2^(32h-2) &lt;= X &lt; 2^(32h)</c>. A level of <c>p</c> words takes
/// <c>Y_q</c> of the level below (<c>q</c> words) to <c>Y'</c> of <c>p</c> words, both scaled by
/// <c>Y*(p) = 2^(16h - 2 + 32p) / sqrt(X)</c>:
/// <list type="bullet">
///   <item><description><c>S = floor(Y_q^2 / 2^(32 * SFirstWord))</c>, the words <c>SFirstWord .. 2q</c> of the
///   square;</description></item>
///   <item><description><c>A_k</c> = the <see cref="AWords"/> words of <c>X</c> from word <see cref="AFirstWord"/>
///   up;</description></item>
///   <item><description><c>R = 2^OneBit - A_k * S</c>, never negative;</description></item>
///   <item><description><c>D = floor(R / 2^DShiftBits)</c>, which fits <see cref="Dw"/> words with 22 bits to
///   spare;</description></item>
///   <item><description><c>dY = floor(Y_q * D / 2^DyShiftBits)</c>;</description></item>
///   <item><description><c>Y' = Y_q * 2^(32 (p - q)) + dY - 1</c>.</description></item>
/// </list>
/// </remarks>
/// <param name="P">The words <c>p</c> of the level.</param>
/// <param name="Q">The words <c>q</c> of the level below that supplies <c>Y_q</c>: <c>floor(p / 2) + 1</c>, and 2 for
/// the first level, which starts from the initial guess.</param>
/// <param name="Dw">The words <c>dw = max(2, ceil(p / 2))</c> of <c>D</c>.</param>
/// <param name="AWords">The words <c>a = min(p + 1, h)</c> of <c>A_k</c>.</param>
/// <param name="AFirstWord">The index <c>h - a</c> of the first word of <c>X</c> that <c>A_k</c> takes.</param>
/// <param name="SFirstWord">The index <c>2q - p - 1</c> (0 or 1 for <c>p &gt;= 3</c>) of the first word of the square
/// <c>Y_q^2</c> that <c>S</c> takes, which makes <c>S</c> exactly <c>p + 1</c> words.</param>
/// <param name="Length">The transform length of the level: the smallest power of two, at least 2, that holds the
/// <c>p + 1 + a</c> words of the product <c>A_k * S</c>.</param>
/// <param name="TwiddleShift">The base-2 logarithm of the transform length of the last level over
/// <paramref name="Length"/>: the shift of every twiddle index when the twiddle table of the last level serves this
/// level.</param>
/// <param name="OneBit">The bit <c>32 (p + a) + 28</c> of the constant that <c>A_k * S</c> is subtracted from: the
/// <c>2^(64p + 60)</c> of the derivation, scaled down by the zero words that <c>A_k</c> lacks when <c>h &lt;
/// p + 1</c>.</param>
/// <param name="DShiftBits">The shift <c>32 a + 28</c> that turns <c>R</c> into <c>D</c>.</param>
/// <param name="DyShiftBits">The shift <c>32 q + 1</c> that turns <c>Y_q * D</c> into <c>dY</c>.</param>
internal readonly record struct InverseSqrtLadderLevel(
    int P,
    int Q,
    int Dw,
    int AWords,
    int AFirstWord,
    int SFirstWord,
    int Length,
    int TwiddleShift,
    int OneBit,
    int DShiftBits,
    int DyShiftBits);
