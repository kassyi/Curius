namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>The kind of call that splits the CPU state machine, which decides where it may stand.</summary>
internal enum SplitPointKind
{
    /// <summary>A call to a device function that reaches a barrier or a warp intrinsic.</summary>
    SuspendingCall,

    /// <summary>A warp shuffle, vote, reduction, <c>Gpu.SyncWarp</c> or <c>Warp.ActiveMask()</c>.</summary>
    WarpShuffle,

    /// <summary>A direct call of <c>Gpu.SyncGrid</c>, with a body or without.</summary>
    GridBarrier
}
