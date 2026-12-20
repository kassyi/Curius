using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Marshaling;

public struct AutoPropertyPair
{
    public int[] A { get; set; }
    public int[] B { get; set; }
}

public struct AutoPropertyInner
{
    public int[] Items;
}

public struct AutoPropertyOuter
{
    public AutoPropertyInner I { get; set; }
    public int N;
}

public struct AutoPropertyGetOnly
{
    public AutoPropertyGetOnly(int[] a)
    {
        A = a;
    }

    public int[] A { get; }
}

[SkipSnapshotConsistency("Checked by the values that AutoPropertyMarshalingTests reads")]
public static partial class AutoPropertyMarshalingKernels
{
    [GpuKernel]
    public static void AutoPropertyKernel(ref int[] x, AutoPropertyPair h, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = x == h.A ? 1 : 0;
            o[1] = h.A == h.B ? 1 : 0;
        }
    }

    [GpuKernel]
    public static void NestedAutoPropertyKernel(AutoPropertyOuter h, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = h.I.Items[0] + h.N;
        }
    }

    [GpuKernel]
    public static void GetOnlyAutoPropertyKernel(ref AutoPropertyGetOnly h, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = h.A[0];
            h.A[1] = 20;
        }
    }
}
