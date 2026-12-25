using System.ComponentModel;

namespace Kassyi.Curius.Core;

/// <summary>
/// The frame of a managed state machine that reaches a warp collective: its number among the frames of the thread, which
/// tells the paths through device functions apart. Generated code implements it. Do not use directly.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IManagedWarpFrame
{
    /// <summary>The number of the frame among the frames of the thread, the same in every thread.</summary>
    uint WarpPath { get; }
}
