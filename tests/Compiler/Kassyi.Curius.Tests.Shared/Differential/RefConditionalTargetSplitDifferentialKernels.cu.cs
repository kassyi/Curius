using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct whose fields are the locations that a ref conditional selects.</summary>
public struct RefConditionalFields
{
    public int A;
    public int B;
}

/// <summary>
/// Assignments whose target is a ref conditional and whose value holds a split, in the forms that keep the order of C#
/// on the CPU state machine. Each lane selects by its own condition and writes its own elements; a shuffle reads the
/// neighbor lane, so a lane that stored before the exchange, or into the other branch, gives a wrong column.
/// </summary>
public static partial class RefConditionalTargetSplitDifferentialKernels
{
    public const uint Full = 0xFFFFFFFFu;

    public const int Stride = 24;

    public static readonly string[] Columns =
    [
        "element_a", "element_b", "local_x", "local_y", "field_a", "field_b", "constant_x", "constant_y",
        "barrier_x", "barrier_y", "compound_a", "compound_b", "compound_x", "compound_y", "guarded_a", "log", "null_p", "null_q",
        "wrapped_x", "wrapped_y", "wrapped_a", "wrapped_b", "wrapped_c", "wrapped_d"
    ];

    [GpuDeviceFunction]
    public static int SyncStore(int[] log, int i)
    {
        Gpu.SyncThreads();
        log[i] = log[i] * 10 + 2;
        return log[i] + 100;
    }

    [GpuKernel]
    public static void TargetsKernel(int[] a, int[] b, int[] c, int[] d, int[] log, int[] output)
    {
        int i = ThreadIndex.X;
        int o = i * Stride;
        bool odd = (i & 1) != 0;

        (odd ? ref a[i] : ref b[i]) = Warp.ShuffleXorSync(Full, i * 3, 1);
        output[o + 0] = a[i];
        output[o + 1] = b[i];

        int x = -1;
        int y = -2;
        (odd ? ref x : ref y) = Warp.ShuffleXorSync(Full, i * 5, 1);
        output[o + 2] = x;
        output[o + 3] = y;

        RefConditionalFields fields = default;
        (i % 3 == 0 ? ref fields.A : ref fields.B) = Warp.ReduceAddSync(Full, i);
        output[o + 4] = fields.A;
        output[o + 5] = fields.B;

        (true ? ref x : ref y) = Warp.ShuffleXorSync(Full, i * 7, 1);
        output[o + 6] = x;
        output[o + 7] = y;

        // The value writes memory, but no local that the condition reads, and choosing a local cannot throw
        (odd ? ref x : ref y) = SyncStore(log, i);
        output[o + 8] = x;
        output[o + 9] = y;

        (odd ? ref c[i] : ref d[i]) += Warp.ShuffleXorSync(Full, c[i], 1);
        output[o + 10] = c[i];
        output[o + 11] = d[i];

        (odd ? ref x : ref y) -= Warp.ShuffleXorSync(Full, x, 1);
        output[o + 12] = x;
        output[o + 13] = y;

        // Only the branch that is taken is indexed: the other index is out of range on every lane
        (i >= 0 ? ref a[i] : ref c[i + 32]) = Warp.ShuffleXorSync(Full, i + 40, 1) + 1;
        output[o + 14] = a[i];
        output[o + 15] = log[i];

        // A null test selects as a comparison does: it reads a local and runs no code of the user
        int? picked = null;
        if (odd)
        {
            picked = i;
        }

        int p = -3;
        int q = -4;
        (picked is null ? ref p : ref q) = Warp.ShuffleXorSync(Full, i * 11, 1);
        (picked is not null ? ref p : ref q) += Warp.ShuffleXorSync(Full, i * 13, 1);
        output[o + 16] = p;
        output[o + 17] = q;

        // Parentheses and the null-forgiving operator around the value, which add nothing to its order
        (odd ? ref x : ref y) = (Warp.ShuffleXorSync(Full, i * 17, 1) + 1);
        (odd ? ref x : ref y) += (Warp.ShuffleXorSync(Full, i, 1) + 2);
        output[o + 18] = x;
        output[o + 19] = y;

        (odd ? ref a[i] : ref b[i]) = (Warp.ShuffleXorSync(Full, i * 19, 1));
        output[o + 20] = a[i];
        output[o + 21] = b[i];

        // The null-forgiving operator is the form under test; on an int it does nothing
        (odd ? ref c[i] : ref d[i]) = Warp.ShuffleXorSync(Full, log[i], 1)!;
        output[o + 22] = c[i];
        output[o + 23] = d[i];
    }
}
