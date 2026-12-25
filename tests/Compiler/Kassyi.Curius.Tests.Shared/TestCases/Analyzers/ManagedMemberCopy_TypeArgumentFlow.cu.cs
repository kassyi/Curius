using Kassyi.Curius.Core;

namespace MemberCopyFlow;

public interface IMark
{
    int K { get; }
}

public partial struct Last : IMark
{
    public int V;
    public int K => V;
}

public partial struct Holder<T> where T : struct, IMark
{
    public int V;
    public int Next => V + 5;
}

public interface INames<T> : IMark where T : struct, IMark
{
    int IMark.K => 3;
}

// Runs a member of its type argument
public partial struct Runs<T> : IMark where T : struct, IMark
{
    public int V;
    public int K => V;
}

// The type argument reaches Runs through the interface only
public partial struct Hands<T> : INames<Runs<T>> where T : struct, IMark
{
    public int V;
}

// The same through a type that holds the type argument of another one
public partial struct Outer<T> where T : struct, IMark
{
    public partial struct Inner<TInner> : INames<Runs<T>> where TInner : struct
    {
        public int V;
    }
}

// The same without a struct constraint: no constructor of a type argument runs, so a type whose member comes from an
// interface is not reached itself, and its type argument counts only where the interface names it
public partial struct LooseHolder<T> where T : IMark
{
    public int V;
    public int Next => V + 5;
}

public interface ILooseNames<T> : IMark where T : IMark
{
    int IMark.K => 3;
}

public partial struct LooseRuns<T> : IMark where T : IMark
{
    public int V;
    public int K => V;
}

public partial struct LooseHands<T> : ILooseNames<LooseRuns<T>> where T : IMark
{
    public int V;
}

// Leads back to LooseHands with another type argument, after the first one was handed on
public partial struct Again : ILooseNames<LooseHands<Last>>
{
    public int V;
}

public interface IDefault : IMark
{
    int IMark.K => 4;
}

// Its type argument has a constraint, but no member of it is reached
public partial struct Keeps<T> : IDefault where T : struct, IMark
{
    public int V;
}

public static partial class Kernels
{
    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void ThroughInterface(int[] result) => result[0] = default(Holder<Hands<Last>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void ThroughOuterType(int[] result) => result[0] = default(Holder<Outer<Last>.Inner<int>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void ThroughTwoTypes(int[] result) => result[0] = default(Holder<Runs<Runs<Last>>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void HandedOn(int[] result) => result[0] = default(LooseHolder<LooseHands<Last>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void HandedOnLater(int[] result) => result[0] = default(LooseHolder<LooseHands<Again>>).Next;

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void Unreached(int[] result) => result[0] = default(LooseHolder<Keeps<Last>>).Next;
}
