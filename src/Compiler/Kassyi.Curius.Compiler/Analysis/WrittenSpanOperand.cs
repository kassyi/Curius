namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>An operand that a span or array method writes (<see cref="WrittenSpanOperands"/>).</summary>
/// <param name="Expression">The span or array that the call writes.</param>
/// <param name="Bounds">
/// The other expressions of the call that choose which elements of it are written: the start and the length of
/// <c>Array.Clear(array, index, length)</c>, or what the length of the source of <c>CopyTo</c> depends on; empty when the
/// call writes the whole operand.
/// </param>
internal readonly record struct WrittenSpanOperand(
    ExpressionSyntax Expression,
    ImmutableArray<ExpressionSyntax> Bounds);
