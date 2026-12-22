#nullable enable
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.Shared.Differential.ConditionalAccessExtensionMethods;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct that holds an array, as a stack array local keeps one in a field.</summary>
public struct StackStorageHolder
{
    public int[] Data;
}

/// <summary>A struct element of a stack array.</summary>
public struct StackStoragePoint
{
    public int X;
    public int Y;
}

/// <summary>A struct whose members take a stack array of their own, outside the frame of the kernel that calls them.</summary>
public partial struct StackStorageMembers
{
    public int V;

    public readonly int Scaled => V * StackStorageAcrossSplitDifferentialKernels.LengthOf(stackalloc int[3]);

    [GpuDeviceFunction]
    public readonly int Sum(int x)
    {
        Span<int> pair = stackalloc int[2];
        pair[0] = V;
        pair[1] = x;
        return pair[0] * 10 + pair[1] + StackStorageAcrossSplitDifferentialKernels.LengthOf(stackalloc int[4]);
    }
}

/// <summary>
/// Kernels whose array local lives across a split point (a block barrier, a warp shuffle, a call that suspends): the
/// elements of the array stay valid until the last state that reads them, for every thread of the block.
/// </summary>
[SkipSnapshotConsistency("Verified by StackStorageAcrossSplitDifferentialTests on the managed, native and CUDA paths")]
public static partial class StackStorageAcrossSplitDifferentialKernels
{
    /// <summary>Sums an array after a barrier.</summary>
    [GpuDeviceFunction]
    public static int SumAfterBarrier(int[] a)
    {
        Gpu.SyncThreads();
        int s = 0;
        for (int i = 0; i < a.Length; i++)
        {
            s += a[i];
        }

        return s;
    }

    /// <summary>Sums an array without a barrier.</summary>
    [GpuDeviceFunction]
    public static int Sum(int[] a)
    {
        int s = 0;
        for (int i = 0; i < a.Length; i++)
        {
            s += a[i];
        }

        return s;
    }

    /// <summary>The constant sizes of the arrays are a uint and a long.</summary>
    [GpuKernel]
    public static void UnsignedAndLongSizeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] a = new int[4u];
        int[] b = new int[3L];
        a[3] = t;
        b[2] = t * 10;
        Gpu.SyncThreads();
        o[t] = a[3] + b[2] + a.Length * 1000 + b.Length * 10000;
    }

    [GpuDeviceFunction]
    public static int LengthOf(Span<int> span) => span.Length;

    /// <summary>The kernel keeps an array in the frame and calls struct members that take stack arrays of their own.</summary>
    [GpuKernel]
    public static void StructMemberStorageKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] kept = [t, 7];
        Gpu.SyncThreads();
        StackStorageMembers s = default;
        s.V = kept[0];
        o[t] = s.Sum(kept[1]) * 1000 + s.Scaled;
    }

    /// <summary>The device function holds its own array across a barrier.</summary>
    [GpuDeviceFunction]
    public static int KeepAcrossBarrier(int v)
    {
        int[] a = [v, v + 1];
        Gpu.SyncThreads();
        return a[0] * 10 + a[1];
    }

    /// <summary>Takes a first array after a barrier, then a second one.</summary>
    [GpuDeviceFunction]
    public static int FirstElementScaled(int[] a, int b) => a[0] * 100 + b;

    /// <summary>A collection expression local read after a barrier.</summary>
    [GpuKernel]
    public static void CollectionExpressionKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = [t, 7, -t];
        Gpu.SyncThreads();
        o[t] = arr[2] * 10 + arr[1];
    }

    /// <summary>The array is written before and after the barriers.</summary>
    [GpuKernel]
    public static void WrittenAroundBarriersKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = [t, 7, -t];
        arr[1] = t + 1;
        Gpu.SyncThreads();
        arr[0] += 5;
        Gpu.SyncThreads();
        o[t] = arr[0] * 100 + arr[1];
    }

    /// <summary>A new array every iteration, with two barriers between its creation and its last read.</summary>
    [GpuKernel]
    public static void InLoopKernel(int[] o)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 3; i++)
        {
            int[] arr = [t, i, 1];
            Gpu.SyncThreads();
            arr[2] += arr[1];
            Gpu.SyncThreads();
            o[t] = o[t] * 10 + arr[2] + arr[0];
        }
    }

    /// <summary>The local is declared first and assigned the collection expression later.</summary>
    [GpuKernel]
    public static void AssignedLocalKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr;
        arr = [t, 7, 1];
        Gpu.SyncThreads();
        o[t] = arr[0] * 10 + arr[1];
    }

    /// <summary>The collection expression is assigned to the array field of a struct local.</summary>
    [GpuKernel]
    public static void StructFieldKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackStorageHolder h = default;
        h.Data = [t, 7, 1];
        Gpu.SyncThreads();
        o[t] = h.Data[0] * 10 + h.Data[1];
    }

    /// <summary>Each thread takes the collection expression of one of two branches.</summary>
    [GpuKernel]
    public static void ConditionalBranchesKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = (t & 1) == 0 ? [t, 7] : [t, 9];
        Gpu.SyncThreads();
        o[t] = arr[0] * 10 + arr[1];
    }

    /// <summary>A temporary array is the argument of a call that suspends.</summary>
    [GpuKernel]
    public static void TemporaryArgumentSuspendingCallKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = SumAfterBarrier([t, 7, 1]);
    }

    /// <summary>The array is read after a warp shuffle of every lane of its warp.</summary>
    [GpuKernel]
    public static void AcrossShuffleKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = [t, 7, 1];
        int warpStart = t & ~31;
        int lanes = Math.Min(32, BlockDimension.X - warpStart);
        uint mask = lanes == 32 ? 0xFFFFFFFFu : (1u << lanes) - 1u;
        int s = Warp.ShuffleXorSync(mask, t, 1);
        o[t] = arr[0] * 100 + s;
    }

    /// <summary>A device function that suspends keeps its own array, called twice.</summary>
    [GpuKernel]
    public static void SuspendingCalleeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int s = KeepAcrossBarrier(t);
        s = s * 100 + KeepAcrossBarrier(t + 1);
        o[t] = s;
    }

    /// <summary>A device function that suspends keeps its own array, called in a loop.</summary>
    [GpuKernel]
    public static void SuspendingCalleeLoopKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int s = 0;
        for (int i = 0; i < 3; i++)
        {
            s += KeepAcrossBarrier(t + i);
        }

        o[t] = s;
    }

    /// <summary>The array is passed to a device function after the barrier.</summary>
    [GpuKernel]
    public static void PassedAfterBarrierKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = [t, 7, 1];
        Gpu.SyncThreads();
        o[t] = Sum(arr) * 10 + arr.Length;
    }

    /// <summary>The array is passed to a device function that suspends.</summary>
    [GpuKernel]
    public static void PassedToSuspendingCallKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = [t, 7, 1];
        o[t] = SumAfterBarrier(arr) + arr[0];
    }

    /// <summary>A temporary array is evaluated before an argument that suspends.</summary>
    [GpuKernel]
    public static void TemporaryBeforeSuspendingArgumentKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = FirstElementScaled([t, 7], Sum([t + 1, 1]) + SumAfterBarrier([1]));
    }

    /// <summary>A second variable names the array, and is written through after the barrier.</summary>
    [GpuKernel]
    public static void AliasKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = [t, 7, 1];
        int[] alias = arr;
        Gpu.SyncThreads();
        alias[1] = 9;
        o[t] = arr[0] * 10 + arr[1];
    }

    /// <summary>The elements are structs.</summary>
    [GpuKernel]
    public static void StructElementsKernel(int[] o)
    {
        int t = ThreadIndex.X;
        StackStoragePoint[] arr = [new StackStoragePoint { X = t, Y = 2 }, new StackStoragePoint { X = 3, Y = t }];
        Gpu.SyncThreads();
        o[t] = arr[0].X * 100 + arr[1].Y;
    }

    /// <summary>The array is declared after the first barrier.</summary>
    [GpuKernel]
    public static void DeclaredAfterBarrierKernel(int[] o)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        int[] arr = [t, 7, 1];
        Gpu.SyncThreads();
        o[t] = arr[0] * 10 + arr[1];
    }

    /// <summary>Two arrays live across the same barrier, each with its own storage.</summary>
    [GpuKernel]
    public static void TwoArraysKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] first = [t, 1];
        int[] second = [t * 2, 3];
        Gpu.SyncThreads();
        o[t] = first[0] * 1000 + first[1] * 100 + second[0] * 10 + second[1];
    }

    /// <summary>The array is read after a barrier, and is a foreach source before it.</summary>
    [GpuKernel]
    public static void ForEachSourceKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int s = 0;
        int[] arr = [t, 1, 2];
        foreach (int v in arr)
        {
            s += v;
            Gpu.SyncThreads();
        }

        o[t] = s;
    }

    /// <summary>A lambda that makes an array of its own, called after a barrier.</summary>
    [GpuKernel]
    public static void LambdaArrayKernel(int[] o)
    {
        int t = ThreadIndex.X;
        Func<int, int> f = x => Sum([x, 1]);
        Gpu.SyncThreads();
        o[t] = f(t);
    }

    /// <summary>A local function that makes an array of its own, called on both sides of a barrier.</summary>
    [GpuKernel]
    public static void LocalFunctionArrayKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int G(int x)
        {
            int[] a = [x, 2];
            return a[0] + a[1];
        }

        int b = G(t);
        Gpu.SyncThreads();
        o[t] = b * 10 + G(t + 1);
    }

    /// <summary>An array of explicit type and elements, read after a barrier.</summary>
    [GpuKernel]
    public static void ArrayCreationInitializerKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = new int[] { t, 7, -t };
        Gpu.SyncThreads();
        o[t] = arr[2] * 10 + arr[1];
    }

    /// <summary>An array of implicit type, read after a barrier.</summary>
    [GpuKernel]
    public static void ImplicitArrayCreationKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = new[] { t, 7, -t };
        Gpu.SyncThreads();
        o[t] = arr[2] * 10 + arr[1];
    }

    /// <summary>An array initializer without a type, read after a barrier.</summary>
    [GpuKernel]
    public static void BareArrayInitializerKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = { t, 7, -t };
        Gpu.SyncThreads();
        o[t] = arr[2] * 10 + arr[1];
    }

    /// <summary>An array of a given length, written before the barrier and read after it.</summary>
    [GpuKernel]
    public static void ArrayWithLengthKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = new int[3];
        arr[2] = -t;
        Gpu.SyncThreads();
        o[t] = arr[2] * 10 + arr[1];
    }

    /// <summary>The same with an implicitly typed local.</summary>
    [GpuKernel]
    public static void ImplicitlyTypedArrayWithLengthKernel(int[] o)
    {
        int t = ThreadIndex.X;
        var arr = new int[3];
        arr[2] = -t;
        Gpu.SyncThreads();
        o[t] = arr[2] * 10 + arr[1];
    }

    /// <summary>A new array is zeroed on every iteration, as C# allocates one.</summary>
    [GpuKernel]
    public static void ArrayWithLengthInLoopKernel(int[] o)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 3; i++)
        {
            int[] arr = new int[3];
            arr[i] += t + 1;
            Gpu.SyncThreads();
            o[t] += arr[0] + arr[1] + arr[2];
        }
    }

    /// <summary>An array of tuples, with its elements written before the barrier and read after it.</summary>
    [GpuKernel]
    public static void TupleArrayWithLengthKernel(int[] o)
    {
        int t = ThreadIndex.X;
        var arr = new (int, int)[3];
        arr[0].Item1 = t;
        arr[2].Item2 = t + 1;
        Gpu.SyncThreads();
        o[t] = arr[0].Item1 * 100 + arr[2].Item2 + arr[1].Item1;
    }

    /// <summary>An array kept across a barrier, read and written with <c>?.</c> and <c>?[]</c> and used as an extension receiver.</summary>
    [GpuKernel]
    public static void ConditionalAccessKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int[] arr = [t, 5, 7];
        Gpu.SyncThreads();
        arr?[1] = arr[0] + 1;
        int? length = arr?.Length;
        int? first = arr?[0];
        int? sum = arr?.SumOfFirstTwo();
        o[t] = length.GetValueOrDefault() * 100000 + sum.GetValueOrDefault() * 1000 + first.GetValueOrDefault();
    }

    /// <summary>A local function that passes a temporary array to a device function, called on both sides of a barrier.</summary>
    [GpuKernel]
    public static void LocalFunctionTemporaryKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int H(int x) => Sum([x, 2, 3]);

        int b = H(t);
        Gpu.SyncThreads();
        o[t] = b * 10 + H(t + 1);
    }
}
