using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A delegate type whose parameter names a lambda uses the other way round.</summary>
public delegate int StackArrayCrossedNames(int[] x, int[] y);

/// <summary>A struct that carries an array through a function.</summary>
public struct StackArrayArgumentHolder
{
    public int[] Items;
}

/// <summary>
/// Kernels that pass a stack array to a local function or a delegate that hands it back or only reads it. The array lives
/// in the loop body, so each iteration has its own.
/// </summary>
[SkipSnapshotConsistency("Verified by StackArrayArgumentDifferentialTests on the managed, native and CUDA paths")]
public static partial class StackArrayArgumentKernels
{
    [GpuKernel]
    public static void ArgumentHandedBackKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = a[t] & 0xFFFF;
        Func<int[], int[]> pick = x => x;
        var copy = pick;
        int[] Same(int[] x) => x;
        Func<int[], int[]> group = Same;
        int[] Longer(int[] x, int[] y)
        {
            if (x.Length > y.Length)
            {
                return x;
            }

            return y;
        }

        int Use(Func<int[], int[]> f, int[] x) => f(x)[1];
        StackArrayArgumentHolder Pass(StackArrayArgumentHolder h) => h;
        Span<int> Tail(Span<int> s) => s.Slice(1);

        int col = t * 10;
        for (int c = 0; c < 10; c++)
        {
            dst[col + c] = 0;
        }

        for (int i = 0; i < 3; i++)
        {
            int[] few = new int[3];
            int[] many = new int[5];
            Span<int> span = stackalloc int[4];
            for (int k = 0; k < 3; k++)
            {
                few[k] = v + i * 10 + k;
                many[k] = v * 2 + i * 10 + k;
                span[k] = v * 3 + i * 10 + k;
            }

            int weight = i + 1;
            dst[col + 0] += pick(few)[0] * weight;
            dst[col + 1] += pick.Invoke(few)[1] * weight;
            dst[col + 2] += copy(few)[2] * weight;
            dst[col + 3] += Same(few)[1] * weight;
            dst[col + 4] += group(many)[1] * weight;
            int[] longer = Longer(few, many);
            dst[col + 5] += longer[2] * weight + longer.Length;
            dst[col + 6] += Use(x => x, few) * weight;
            dst[col + 7] += Pass(new StackArrayArgumentHolder { Items = many }).Items[2] * weight;
            Span<int> tail = Tail(span);
            dst[col + 8] += tail[0] * weight + tail.Length;
            Same(few)[0] = v + 7;
            dst[col + 9] += few[0] * weight;
        }
    }

    [GpuKernel]
    public static void DelegateThatDoesNotStoreKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = a[t] & 0xFFFF;
        int[] kept = a;
        int sum = 0;
        Action<int[]> keep = x => { kept = x; };
        void Apply(Action<int[]> f, int[] x)
        {
            if (f != null)
            {
                f(x);
            }

            sum += x[0];
        }

        void ApplyOptional(int[] x, Action<int[]> f = null)
        {
            if (f != null)
            {
                f(x);
            }

            sum += x[1];
        }

        StackArrayCrossedNames crossed = (y, x) =>
        {
            kept = x;
            return y[2];
        };

        int col = t * 4;
        for (int c = 0; c < 4; c++)
        {
            dst[col + c] = 0;
        }

        for (int i = 0; i < 3; i++)
        {
            int[] own = new int[3];
            for (int k = 0; k < 3; k++)
            {
                own[k] = v + i * 10 + k;
            }

            sum = 0;
            Apply(null, own);
            dst[col + 0] += sum * (i + 1);
            sum = 0;
            ApplyOptional(own);
            dst[col + 1] += sum * (i + 1);
            dst[col + 2] += crossed(x: own, y: a) * (i + 1);
        }

        sum = 0;
        Apply(keep, a);
        ApplyOptional(a, keep);
        dst[col + 3] = kept[t] + sum;
    }
}
