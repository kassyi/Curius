using System.Collections;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// The Add that C# calls for an element of a collection expression is analyzed like a written call of it
public partial struct WritingAddBag : IEnumerable
{
    public int Count;

    // Writes memory through its argument
    [GpuDeviceFunction]
    public void Add(int[] cells)
    {
        cells[ThreadIndex.X] = 1;
        Count++;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public partial struct QuietAddBag : IEnumerable
{
    public int Count;

    [GpuDeviceFunction]
    public void Add(int[] cells)
    {
        Count += cells.Length;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public static partial class CollectionExpressionAddAnalysisKernels
{
    // The Add writes cells; the read under the condition of the barrier meets the barrier again
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WritingAddKernel(int[] cells)
    {
        WritingAddBag bag = [cells];
        if (cells[0] == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void QuietAddKernel(int[] cells)
    {
        QuietAddBag bag = [cells];
        if (cells[0] == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The initializer form of the same Add
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WritingAddInitializerKernel(int[] cells)
    {
        var bag = new WritingAddBag { cells };
        if (cells[0] == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    // The array is [GpuReadOnly]: the Add writes it
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ReadOnlyElementKernel([GpuReadOnly] int[] r, int[] o)
    {
        WritingAddBag bag = [r];
        o[0] = bag.Count;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ReadOnlyInitializerKernel([GpuReadOnly] int[] r, int[] o)
    {
        var bag = new WritingAddBag { r };
        o[0] = bag.Count;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ReadOnlyQuietKernel([GpuReadOnly] int[] r, int[] o)
    {
        QuietAddBag bag = [r];
        o[0] = bag.Count;
    }

    // The Add of a BCL struct has no device form: the initializer reports it at the element
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UnmappedBclAddKernel(int[] r)
    {
        var bag = new System.Collections.Immutable.ImmutableArray<int> { r.Length };
        r[0] = bag.Length;
    }

    // The Add stores the thread index in the collection, so the condition on what it holds is not uniform
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void VariantAddKernel(int[] cells)
    {
        VariantAddBag bag = [1];
        if (bag.Sum == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }
}

public partial struct VariantAddBag : IEnumerable
{
    public int Sum;

    [GpuDeviceFunction]
    public void Add(int value)
    {
        Sum += ThreadIndex.X + value;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

// The declared constructor stores the thread index, which C# runs for [] and for [x] before the first Add
public partial struct VariantCtorBag : IEnumerable
{
    public int Field;

    public VariantCtorBag()
    {
        Field = ThreadIndex.X;
    }

    [GpuDeviceFunction]
    public void Add(int value)
    {
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public static partial class CollectionExpressionAddAnalysisKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void VariantCtorEmptyKernel(int[] cells)
    {
        VariantCtorBag bag = [];
        if (bag.Field == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void VariantCtorElementKernel(int[] cells)
    {
        VariantCtorBag bag = [1];
        if (bag.Field == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }
}

// The item conversion of the element gives the thread index, which the Add stores; a spread converts each item of its
// source with the same conversion
public partial struct VariantItem
{
    public int Value;

    public VariantItem(int value)
    {
        Value = value;
    }

    [GpuDeviceFunction]
    public static implicit operator VariantItem(int value) => new VariantItem(ThreadIndex.X + value);
}

public partial struct ItemStoreBag : IEnumerable
{
    public int Last;

    [GpuDeviceFunction]
    public void Add(VariantItem item)
    {
        Last = item.Value;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public static partial class CollectionExpressionAddAnalysisKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void VariantItemElementKernel(int[] source)
    {
        ItemStoreBag bag = [source[0]];
        if (bag.Last == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void VariantItemSpreadKernel(int[] source)
    {
        ItemStoreBag bag = [..source];
        if (bag.Last == 0)
        {
            Gpu.SyncThreads();
        }

        Gpu.SyncThreads();
    }
}

// The item conversion waits at a block barrier: a collection expression under a condition that depends on the thread
// reaches it through the conversion that C# calls for each item of a spread, as it does through a written conversion
public partial struct WaitingItem
{
    public int Value;

    [GpuDeviceFunction]
    public static implicit operator WaitingItem(int value)
    {
        Gpu.SyncThreads();
        return new WaitingItem { Value = value };
    }
}

public partial struct WaitingItemBag : IEnumerable
{
    public int Last;

    [GpuDeviceFunction]
    public void Add(WaitingItem item)
    {
        Last = item.Value;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public static partial class CollectionExpressionAddAnalysisKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WaitingItemSpreadKernel(int[] source)
    {
        if (ThreadIndex.X < 16)
        {
            WaitingItemBag bag = [..source];
            source[0] = bag.Last;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void WaitingItemElementKernel(int[] source)
    {
        if (ThreadIndex.X < 16)
        {
            WaitingItemBag bag = [source[1]];
            source[0] = bag.Last;
        }
    }
}
