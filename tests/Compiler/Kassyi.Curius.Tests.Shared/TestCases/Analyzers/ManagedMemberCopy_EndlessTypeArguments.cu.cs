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
    public static void Finite(int[] result) => result[0] = default(Holder<Wrap<Wrap<Wrap<Wrap<Wrap<Wrap<Leaf>>>>>>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void GrowsOnce(int[] result) => result[0] = default(Holder<Start>).Next;
}
