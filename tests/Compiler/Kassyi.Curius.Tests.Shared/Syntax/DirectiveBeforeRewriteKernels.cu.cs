#define DIRECTIVE_BEFORE_REWRITE
// ReSharper disable All
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>A value whose operator macro makes the managed path copy the bodies that use it.</summary>
public partial struct DirectiveValue
{
    public int V;

    [GpuOperatorMacro(typeof(DirectiveValue), nameof(Add))]
    public static DirectiveValue operator +(DirectiveValue left, DirectiveValue right) => throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref DirectiveValue result, DirectiveValue left, DirectiveValue right) =>
        result.V = left.V + right.V;
}

/// <summary>
/// Conditional compilation and region directives right before a statement that the managed path writes anew: a call of a
/// device function that has a managed copy, and an operator macro. <see cref="DirectiveBeforeRewriteTests"/> checks the
/// values on the native target, <c>DirectiveBeforeRewriteManagedTests</c> on the managed path.
/// </summary>
public static partial class DirectiveBeforeRewriteKernels
{
    [GpuDeviceFunction]
    private static void Mark(ref int count)
    {
        DirectiveValue a = default;
        a.V = 50;
        DirectiveValue c = default;
        c = a + a;
        count += c.V;
    }

    [GpuKernel]
    public static void DirectiveKernel(int[] result)
    {
        int count = 0;
#if DIRECTIVE_BEFORE_REWRITE
        count += 7;
#else
        count += 1000;
#endif
        Mark(ref count);
        DirectiveValue a = default;
        a.V = count;
#region Operator macro
        a = a + a;
#endregion
        Mark(ref count);
        result[0] = a.V;
        result[1] = count;
    }

    // The barrier splits the body where the region begins
    [GpuDeviceFunction]
    private static int AddAfterBarrier(int value)
    {
        int sum = 10;
        Gpu.SyncThreads();
#region After the barrier
        sum += value;
#endregion
        return sum;
    }

    [GpuKernel]
    public static void RegionBarrierKernel(int[] result)
    {
        int t = ThreadIndex.X;
        result[t] = AddAfterBarrier(t);
    }
}
