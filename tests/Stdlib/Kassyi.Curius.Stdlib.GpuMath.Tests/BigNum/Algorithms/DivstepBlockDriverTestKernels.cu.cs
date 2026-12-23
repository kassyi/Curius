using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>The background pieces that the tests of <see cref="DivstepBlockDriver"/> enqueue behind the turns.</summary>
[SkipSnapshotConsistency("Tested in DivstepBlockDriverTests")]
[ExcludeFromCodeCoverage]
public static partial class DivstepBlockDriverTestKernels
{
    /// <summary>Copies the low 64-bit word of <c>f</c> in a window (its first two words) into slot <paramref name="turn"/>.</summary>
    [GpuKernel]
    public static void CopyLowWordKernel(uint[] window, uint[] slots, int turn)
    {
        if (ThreadIndex.X == 0)
        {
            slots[2 * turn] = window[0];
            slots[(2 * turn) + 1] = window[1];
        }
    }

    /// <summary>
    /// Sets the mapped "running" word <c>signal[1]</c>, spins until the host sets <c>signal[0]</c> or
    /// <paramref name="boundCycles"/> pass, then clears the running word.
    /// </summary>
    [GpuKernel]
    public static void SpinKernel(uint[] signal, ulong boundCycles)
    {
        if (ThreadIndex.X == 0)
        {
            Gpu.StoreCachedGlobal(ref signal[1], 1u);
            Gpu.ThreadFenceSystem();
            ulong start = Gpu.Clock64();
            while (Gpu.LoadCachedGlobal(ref signal[0]) == 0)
            {
                Gpu.ThreadFenceSystem();
                if (Gpu.Clock64() - start > boundCycles)
                {
                    break;
                }
            }

            Gpu.StoreCachedGlobal(ref signal[1], 0u);
            Gpu.ThreadFenceSystem();
        }
    }
}
