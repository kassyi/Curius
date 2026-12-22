// ReSharper disable All
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A <c>while</c> loop whose odd lanes <c>continue</c> in the first iteration: the even lanes leave the loop in that
/// iteration, and the odd lanes meet them again at the read of the next iteration.
/// </summary>
public static partial class WarpActiveMaskContinueMergeDifferentialKernels
{
    // r[t] is the mask the odd lanes read before the continue (the even lanes read none), r[t + 32] the mask of the read
    // after it, where the lanes that left in the first iteration and the odd lanes of the second one execute the same
    // statement together. The parameter keeps the loop from being removed.
    [GpuKernel]
    public static void ContinueMergeKernel(uint[] r, int u)
    {
        int t = ThreadIndex.X;
        int n = 0;
        uint a = 0u;
        uint b = 0u;
        while (true)
        {
            n++;
            if ((t & 1) == 1)
            {
                a = Warp.ActiveMask();
                if (n < 2)
                {
                    continue;
                }
            }

            b = Warp.ActiveMask();
            break;
        }

        r[t] = a;
        r[t + 32] = b + (uint)u;
    }
}
