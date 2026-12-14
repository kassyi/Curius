// ReSharper disable All
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Generator;

public static partial class SourceGeneratorTestKernels
{
    [GpuKernel]
    public static void MyTestKernel(int[] a, int[] b, int[] c)
    {
        c[0] = a[0] + b[0];
    }
}

