using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A field of a field of <see cref="ReadonlySetterTupleCell"/>.</summary>
public struct ReadonlySetterInner
{
    public int Hits;
}

/// <summary>
/// A struct whose getters change the struct by deconstruction, the form of assignment that no operator names: a flat
/// target, a nested one, and a field of a field. Each set accessor is readonly, which C# lets run on a readonly variable.
/// </summary>
public partial struct ReadonlySetterTupleCell
{
    public int[] Data;
    public int Slot;
    public int Reads;
    public ReadonlySetterInner Inner;

    public int Flat
    {
        get
        {
            (Reads, _) = (Reads + 1, 0);
            return Data[Slot];
        }
        readonly set => Data[Slot] = value;
    }

    public int Nested
    {
        get
        {
            ((Reads, _), _) = ((Reads + 1, 0), 0);
            return Data[Slot];
        }
        readonly set => Data[Slot] = value;
    }

    public int FieldOfField
    {
        get
        {
            (Inner.Hits, _) = (Inner.Hits + 1, 0);
            return Data[Slot];
        }
        readonly set => Data[Slot] = value;
    }
}

/// <summary>
/// Differential kernels for a getter that changes the receiver by deconstruction, used before a readonly setter (a
/// compound assignment, ++) and as a plain read.
/// </summary>
[SkipSnapshotConsistency("Verified by ReadonlySetterTupleGetterTests, which compares every path with the C# oracle")]
public static partial class ReadonlySetterTupleGetterKernels
{
    /// <summary>The columns of every kernel of this class: one row of this many values for each thread.</summary>
    public static readonly string[] Columns = ["c0", "c1", "c2", "c3", "c4", "c5", "c6", "c7"];

    private const int ColumnCount = 8;

    // A getter that changes the struct by deconstruction runs on the variable of the element before the readonly setter
    // of a compound assignment and of ++. The odd columns hold how many times it changed the receiver
    [GpuKernel]
    public static void CompoundKernel(int[] a, ReadonlySetterTupleCell[] cells, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int row = t * ColumnCount;
        for (int c = 0; c < ColumnCount; c++)
        {
            cells[row + c].Data[row + c] = a[t] % 1000 + c;
        }

        cells[row + 0].Flat += 5;
        cells[row + 0].Data[row + 1] = cells[row + 0].Reads;
        cells[row + 2].Nested += 5;
        cells[row + 2].Data[row + 3] = cells[row + 2].Reads;
        cells[row + 4].FieldOfField += 5;
        cells[row + 4].Data[row + 5] = cells[row + 4].Inner.Hits;
        cells[row + 6].Flat++;
        cells[row + 6].Data[row + 7] = cells[row + 6].Reads;
    }

    // The same getters as plain reads, which change the receiver too: the odd columns hold the count of changes and the
    // value that the read returned
    [GpuKernel]
    public static void ReadKernel(int[] a, ReadonlySetterTupleCell[] cells, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int row = t * ColumnCount;
        for (int c = 0; c < ColumnCount; c++)
        {
            cells[row + c].Data[row + c] = a[t] % 1000 + c;
        }

        int flat = cells[row + 0].Flat;
        cells[row + 0].Data[row + 1] = cells[row + 0].Reads * 1000 + flat;
        int nested = cells[row + 2].Nested;
        cells[row + 2].Data[row + 3] = cells[row + 2].Reads * 1000 + nested;
        int field = cells[row + 4].FieldOfField;
        cells[row + 4].Data[row + 5] = cells[row + 4].Inner.Hits * 1000 + field;
        cells[row + 6].Flat += cells[row + 6].Flat;
        cells[row + 6].Data[row + 7] = cells[row + 6].Reads;
    }
}
