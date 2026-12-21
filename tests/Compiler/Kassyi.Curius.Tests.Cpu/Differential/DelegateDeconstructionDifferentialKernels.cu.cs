#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cpu.Differential;

/// <summary>
/// Kernels that call a delegate local after a deconstruction replaced the lambda it held, beside a read of the local
/// that the new lambda writes. CPU only: on CUDA each lambda has a closure type of its own, so the analyzer rejects
/// the assignment (CURI0003).
/// </summary>
public static partial class DelegateDeconstructionDifferentialKernels
{
    // C#: g is 0 before the call, which writes g and returns 1: g = 1, then y = 0
    [GpuKernel]
    public static void ReplacedByDeconstructionKernel(int[] o, int x)
    {
        int g = 0;
        Func<int, int> d = v => v + 1;
        Func<int, int> other = v =>
        {
            g = x + 4;
            return v;
        };
        int y;
        (d, y) = (other, 0);
        g += d(1);
        o[0] = g + y;
    }

    // C#: the swap gives a the lambda that writes g, so g is 1 and b(10) is 11: 12
    [GpuKernel]
    public static void SwappedKernel(int[] o, int x)
    {
        int g = 0;
        Func<int, int> a = v => v + 1;
        Func<int, int> b = v =>
        {
            g = x + 4;
            return v;
        };
        (a, b) = (b, a);
        g += a(1);
        o[0] = g + b(10);
    }
}
