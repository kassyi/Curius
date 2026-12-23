using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Layout;

public struct Box<T> where T : struct
{
    public T Item;
}

// Creates a larger construction of a generic struct with a constant type argument: Fin<int> creates Fin<Box<int>>,
// which creates itself; the set of constructions is finite
public struct Fin<T> where T : struct
{
    public int N;

    public Fin(int n)
    {
        N = n > 0 ? new Fin<Box<int>>(n - 1).N + 1 : 0;
    }
}

public static partial class FiniteGrowthKernels
{
    [GpuKernel]
    public static void FiniteGrowthKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        data[tid] = new Fin<int>(tid).N;
    }

    // head is the first element of the array that the second argument holds: the writes show through it
    [GpuKernel]
    public static void SingleConstructionKernel(in int head, GrowthSelf<int[]> b)
    {
        if (ThreadIndex.X == 0)
        {
            b.Leaf[1] = head;
            b.Leaf[0] += 10;
            b.Leaf[2] = head;
        }
    }

    [GpuKernel]
    public static void SecondConstructionKernel(
        in int head,
        GrowthTag<GrowthSelf<int[]>> tag,
        ReadOnlySpan<GrowthSelf<int>> first,
        GrowthSelf<int[]> second)
    {
        if (ThreadIndex.X == 0)
        {
            second.Leaf[1] = head;
            second.Leaf[0] += 10;
            second.Leaf[2] = head;
        }
    }

    [GpuKernel]
    public static void TwoFieldsKernel(in int head, GrowthPair pair)
    {
        if (ThreadIndex.X == 0)
        {
            pair.Second.Leaf[1] = head;
            pair.Second.Leaf[0] += 10;
            pair.Second.Leaf[2] = head;
        }
    }
}

// Names its own construction in a property: every construction of it ends, and the launcher names each one
public struct GrowthSelf<T>
{
    public T Leaf;
    public GrowthSelf<T> Me => this;
}

// Does not use its type argument
public struct GrowthTag<T>
{
    public int X;
}

public struct GrowthPair
{
    public GrowthSelf<int> First;
    public GrowthSelf<int[]> Second;
}
