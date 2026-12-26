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
/// <param name="PassedAgain">
/// The fields that the managed code can neither name nor reach through a stub (a field of a type it cannot name, a
/// <c>ref</c> field, a volatile field, a fixed buffer outside an unsafe build), which every resume of the managed state
/// machine passes again as they were passed; the body must not change them. The frame of a caller that reaches them keeps
/// their values for the call (<see cref="KeptArgument"/>). The native frame keeps them all, except for the references
/// inside them.
/// </param>
public sealed record KeptParameter(
    IParameterSymbol Parameter,
    ImmutableArray<ImmutableArray<StructAbiMember>> Values,
    ImmutableArray<ImmutableArray<StructAbiMember>> References,
    ImmutableArray<ImmutableArray<StructAbiMember>> PassedAgain);
