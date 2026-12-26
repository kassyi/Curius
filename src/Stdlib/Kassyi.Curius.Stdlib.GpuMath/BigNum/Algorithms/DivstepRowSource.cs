namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>Where the rows <c>f</c> and <c>g</c> of an apply or a product piece are read from.</summary>
/// <param name="F">The buffer of <c>f</c>.</param>
/// <param name="G">The buffer of <c>g</c> (may be <paramref name="F"/>).</param>
/// <param name="FBase">The first word of <c>f</c> in <paramref name="F"/>.</param>
/// <param name="GBase">The first word of <c>g</c> in <paramref name="G"/>.</param>
/// <param name="FWords">The words of <c>f</c>; words past them read as copies of its sign (two's complement) or 0.</param>
/// <param name="GWords">The words of <c>g</c>.</param>
/// <param name="Form">Two's complement, or a magnitude with the sign words in <paramref name="Signs"/>.</param>
/// <param name="Signs">Word 0: the sign of <c>f</c>, word 1: the sign of <c>g</c> (nonzero: negative), for
/// <see cref="DivstepOperandForm.SignMagnitude"/>; else any buffer.</param>
/// <param name="Resolved">When <paramref name="ResolveLevelWords"/> is positive, the device word with the window level
/// of the tree to read, which replaces the bases and word counts.</param>
/// <param name="ResolveLevelWords">The words <c>S / 32</c> of a level-0 window row of the tree, or 0.</param>
internal readonly record struct DivstepRowSource(
    GpuBigUInt F,
    GpuBigUInt G,
    int FBase,
    int GBase,
    int FWords,
    int GWords,
    DivstepOperandForm Form,
    GpuBigUInt Signs,
    GpuBigUInt Resolved,
    int ResolveLevelWords);
