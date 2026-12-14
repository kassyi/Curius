using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases;

public static partial class GEN_57_InOutArrayMarshaling
{
    [GpuKernel]
    public static void InOutKernel([In, Out] float[] data, int n)
    {
        int idx = ThreadIndex.X + BlockIndex.X * BlockDimension.X;
        if (idx < n)
        {
            data[idx] *= 2.0f;
        }
    }
}
