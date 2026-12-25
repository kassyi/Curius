using System;
using Kassyi.Curius.Core;

namespace MemberCopyEndless;

public interface IMark
{
    int K { get; }
}

// The interface of Grow<int> is named for Grow<Grow<int>>, whose own one is named for a larger type again
public interface IGrows<T> : IMark where T : struct, IMark
{
    int IMark.K => 3;
}

public partial struct Grow<T> : IGrows<Grow<Grow<T>>> where T : struct
{
    public int V;
}

public partial struct Leaf : IMark
{
    public int V;
    public int K => V;
}

// Two types that name each other and themselves: 2^n constructions after n steps
public interface IBranches<T0, T1> : IMark where T0 : struct, IMark where T1 : struct, IMark
{
    int IMark.K => 3;
}

public partial struct Left<T> : IBranches<Left<Left<T>>, Right<Left<T>>> where T : struct
{
    public int V;
}

public partial struct Right<T> : IBranches<Left<Right<T>>, Right<Right<T>>> where T : struct
{
    public int V;
}

// Swapping two type arguments grows nothing
public interface ISwaps<T> : IMark where T : struct, IMark
{
    int IMark.K => 5;
}

public partial struct Swap<T0, T1> : ISwaps<Swap<T1, T0>> where T0 : struct where T1 : struct
{
    public int V;
}

// Grows once and ends
public partial struct Wrap<T> : IMark where T : struct, IMark
{
    public T Inner;
    public int K => Inner.K + 1;
}

// The interface of Once is named for a larger type than IStep<Once>, whose members lead back to Once
public interface IStep<T> : IMark where T : struct, IMark
{
    int IMark.K => 4;
}

public partial struct Once : IStep<Wrap<Once>>
{
    public int V;
}

public partial struct Start : IStep<Once>
{
    public int V;
}

public partial struct Holder<T> where T : struct, IMark
{
    public T Inner;
    public int V;
    public int Next => V + 5;
}

public static partial class Kernels
{
    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void Endless(int[] result) => result[0] = default(Holder<Grow<int>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void EndlessBranches(int[] result) => result[0] = default(Holder<Left<int>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void Swaps(int[] result) => result[0] = default(Holder<Swap<int, byte>>).Next;

    // More than 32 constructions, each smaller than the one before
    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void Deep(int[] result) =>
        result[0] = default(Holder<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Leaf>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void Finite(int[] result) => result[0] = default(Holder<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Leaf>>>>>>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void GrowsOnce(int[] result) => result[0] = default(Holder<Start>).Next;
}
