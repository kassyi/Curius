#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>Kernels that compare array arguments with <c>==</c>, which in C# tells two array objects apart.</summary>
public static partial class EmptyArrayIdentityDifferentialKernels
{
    /// <summary>Stores whether <paramref name="x"/> and <paramref name="y"/> are one array.</summary>
    [GpuKernel]
    public static void CompareKernel(int[]? x, int[]? y, int[] o)
    {
        o[0] = x == y ? 1 : 0;
    }

    /// <summary>Stores which of the three pairs are one array, as bits, and which array is null.</summary>
    [GpuKernel]
    public static void CompareThreeKernel(int[]? x, float[]? other, int[]? y, int[]? z, int[] o)
    {
        o[0] = (x == y ? 1 : 0) | (y == z ? 2 : 0) | (x == z ? 4 : 0) | (other == null ? 8 : 0) |
            (x == null ? 16 : 0);
    }

    /// <summary>The same comparison through <c>in</c> parameters, the only arrays beside a by-value result.</summary>
    [GpuKernel]
    public static int CompareInKernel(in int[] x, in int[] y)
    {
        return x == y ? 1 : 0;
    }
}
