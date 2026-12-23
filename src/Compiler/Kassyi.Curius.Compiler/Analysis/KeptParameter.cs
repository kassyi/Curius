using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// A by-value ref struct parameter that the CPU state machine keeps across a split (<see cref="KeptParameters"/>).
/// </summary>
/// <param name="Parameter">The parameter.</param>
/// <param name="Values">
/// The parts that hold no reference, which the frame keeps. One empty path stands for the whole parameter.
/// </param>
/// <param name="References">
/// The parts that hold one (a span), which the body leaves as they were passed: every resume passes them again.
/// </param>
public sealed record KeptParameter(
    IParameterSymbol Parameter,
    ImmutableArray<ImmutableArray<StructAbiMember>> Values,
    ImmutableArray<ImmutableArray<StructAbiMember>> References);
