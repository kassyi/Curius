namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Work that runs on the device while the host computes the next subtree of a divstep block: the block driver calls
/// <see cref="EnqueueAfter"/> on its own thread, right after it enqueued a turn and before it waits for that turn.
/// </summary>
internal interface IDivstepBackground
{
    /// <summary>
    /// Enqueues at most one capped piece of work on the workspace stream, behind turn <paramref name="turn"/>; called
    /// once for each turn but the last. It may only enqueue: no wait, no allocation, no host work beyond the enqueue.
    /// </summary>
    /// <param name="turn">The turn the piece follows, from 0.</param>
    void EnqueueAfter(int turn);
}
