using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The parts of a by-value ref struct argument that the managed frame of a suspending callee cannot keep, split by what
/// the frame of the caller can do for them (<see cref="KeptParameters.GetKeptByCaller"/>).
/// </summary>
/// <param name="Values">
/// The parts that the caller reaches: its frame keeps their values from the first entry of the call to its end, and
/// every resume passes those instead of the ones that the variable has by then.
/// </param>
/// <param name="Unkept">
/// The parts that neither of the two reaches, which every resume passes as the variable has them. One empty path stands
/// for the whole argument.
/// </param>
internal sealed record KeptArgument(
    ImmutableArray<ImmutableArray<StructAbiMember>> Values,
    ImmutableArray<ImmutableArray<StructAbiMember>> Unkept)
{
    /// <summary>The callee keeps the argument itself.</summary>
    public static KeptArgument None { get; } = new(ImmutableArray<ImmutableArray<StructAbiMember>>.Empty,
        ImmutableArray<ImmutableArray<StructAbiMember>>.Empty);

    /// <summary>Nothing keeps any part of the argument.</summary>
    public static KeptArgument Lost { get; } = new(ImmutableArray<ImmutableArray<StructAbiMember>>.Empty,
        ImmutableArray.Create(ImmutableArray<StructAbiMember>.Empty));
}
