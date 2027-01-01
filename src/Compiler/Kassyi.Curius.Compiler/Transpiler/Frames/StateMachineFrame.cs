using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Transpiler.Frames;

/// <summary>The frame of a CPU state machine, decided before the native or managed writer spells it.</summary>
/// <param name="CopiedParameters">The by-value parameters copied into the frame on the first entry, in order.</param>
/// <param name="Slots">The hoisted locals, in the order the lowering declares them.</param>
/// <param name="CallFrameCallees">The function of each call that may suspend, in frame index order.</param>
/// <param name="WarpSiteCount">The warp collectives of the body, numbered from 0.</param>
internal sealed record StateMachineFrame(
    ImmutableArray<IParameterSymbol> CopiedParameters,
    ImmutableArray<FrameSlot> Slots,
    ImmutableArray<IMethodSymbol> CallFrameCallees,
    int WarpSiteCount)
{
    /// <summary>The by-value ref struct parameters that the frame keeps across a split.</summary>
    public ImmutableArray<KeptParameter> KeptParameters { get; init; } = ImmutableArray<KeptParameter>.Empty;

    /// <summary>
    /// The by-value arguments of the suspending calls that the managed frame keeps for a callee that cannot reach them.
    /// </summary>
    public ImmutableArray<ManagedKeptArgument> KeptArguments { get; init; } = ImmutableArray<ManagedKeptArgument>.Empty;

    /// <summary>The member that holds the elements of each array value of the frame (<see cref="FrameSlotKind.StackStorage"/>).</summary>
    public Dictionary<StackStorageKey, string> GetStackStorageMembers()
    {
        var members = new Dictionary<StackStorageKey, string>();
        foreach (var slot in Slots)
        {
            if (slot is { Kind: FrameSlotKind.StackStorage, StorageKey: { } key })
            {
                members[key] = slot.Name;
            }
        }

        return members;
    }
}
