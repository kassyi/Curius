namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// A spin wait for hand-overs of about a microsecond between pinned threads. It spins without a system call first, then
/// gives the processor away on every step, so that a thread sharing the processor can make the progress waited for.
/// </summary>
/// <remarks>
/// <see cref="SpinWait"/> gives the processor away after about ten steps, which would put system calls into the normal
/// hand-over.
/// </remarks>
internal struct YieldingSpinner
{
    private const int SpinsBeforeYield = 4096;

    private int _spins;

    /// <summary>Waits one step.</summary>
    public void SpinOnce()
    {
        if (_spins < SpinsBeforeYield)
        {
            _spins++;
            Thread.SpinWait(1);
        }
        else
        {
            Thread.Yield();
        }
    }
}
