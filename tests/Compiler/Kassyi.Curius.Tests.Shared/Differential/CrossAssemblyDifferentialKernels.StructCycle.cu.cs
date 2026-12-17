#nullable enable
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Shared.Differential;

public static partial class CrossAssemblyDifferentialKernels
{
    public static readonly string[] StructCycleColumns =
    [
        "cycle_used_by_library",
        "cycle_used_by_none",
        "cycle_with_outside_field",
        "cycle_of_three",
        "cycle_with_private_nested",
        "cycle_with_one_sided_outside_field",
        "cycle_of_ref_struct_conversions",
    ];

    [GpuKernel]
    public static void CrossAssemblyStructCycleKernel(int[] xs, int[] ys, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= xs.Length)
        {
            return;
        }

        int x = xs[tid] & 0x3FF;
        int y = ys[tid] & 0x3FF;
        int o = tid * 7;

        r[o + 0] = LibCycleKernels.RoundTrip(x);

        var solo = new LibSoloCart { X = x };
        r[o + 1] = solo.Polar.Cart.X;

        var tagged = new LibTaggedCart { Tag = new LibCycleTag { T = y }, X = x };
        r[o + 2] = tagged.Polar.Cart.X;

        var ring = new LibRingA { V = x };
        r[o + 3] = ring.Next.Next.Next.V;

        var outer = new LibOuterCart { X = x };
        r[o + 4] = outer.RoundTrip;

        var odd = new LibOddM { X = x };
        r[o + 5] = odd.Go.Back.X;

        var first = new LibRefCycleA { V = x };
        LibRefCycleB second = first;
        LibRefCycleA back = second;
        r[o + 6] = back.V;
    }
}
