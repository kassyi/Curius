using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

[SkipSnapshotConsistency("Analyzer test case: StructIndexerDiagnosticsTests")]
public static partial class StructIndexerUnsupported
{
    public struct Cell
    {
        public int A;

        public int this[int i]
        {
            get => A + i;
            set => A = value - i;
        }
    }

    public struct RefCell
    {
        public int[] Data;

        public ref int this[int i] => ref Data[i];
    }

    public struct Many
    {
        public int this[params int[] xs] => xs.Length;
    }

    [GpuKernel]
    public static void IndexerKernel(int[] output, Cell cell, RefCell refCell, Many many, int[] numbers)
    {
        cell[1] += 5;
        cell[0]++;
        int stored = (cell[1] = 3);
        output[0] = refCell[0] + stored;
        output[1] = many[numbers];
        int n = 0;
        cell[n++] = n;
    }

    public struct Keyed
    {
        public int this[string key] => key.Length;
    }

    public struct Boxed
    {
        public object this[int i] => null;
    }

    [GpuKernel]
    public static void ReferenceTypeIndexerKernel(int[] output, Keyed keyed, Boxed boxed)
    {
        output[0] = keyed["k"];
        output[1] = boxed[0] == null ? 0 : 1;
    }

    public struct DeviceLess
    {
        public int this[System.DateTime when] => 1;

        public decimal this[long i] => 2;
    }

    [GpuKernel]
    public static void DeviceLessIndexerKernel(int[] output, DeviceLess deviceLess)
    {
        output[0] = deviceLess[default(System.DateTime)];
        output[1] = (int)deviceLess[0L];
    }

    // Cell at offset 1 of a packed struct: its accessors would read it at a misaligned address
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]
    public struct PackedCell
    {
        public byte Tag;
        public Cell Inner;
    }

    [GpuKernel]
    public static void UnalignedIndexerKernel(int[] output, PackedCell[] cells)
    {
        output[0] = cells[0].Inner[1];
        cells[0].Inner[0] = 2;
    }

    public struct Grid
    {
        public int this[int x, int y] => 10 * x + y;
    }

    // The arguments interfere with each other and with the receiver, which C++ evaluates before their temporaries; a
    // receiver that reads nothing they write is sequenced as usual
    [GpuKernel]
    public static void ReceiverInterferenceKernel(int[] output, Grid[] grids)
    {
        int i = 0;
        output[0] = grids[i++][i++, i];
        output[1] = grids[0][i++, i];
    }

    // The same Cell at offset 1 of a PackedCell reached through a pointer; Cell at offset 4 of an aligned struct is used
    public struct AlignedCell
    {
        public int Tag;
        public Cell Inner;
    }

    [GpuKernel]
    public static unsafe void PointerIndexerKernel(int[] output, PackedCell* packed, AlignedCell* aligned)
    {
        output[0] = packed->Inner[1];
        packed->Inner[0] = 2;
        output[1] = aligned->Inner[1];
        aligned->Inner[0] = 2;
    }

    public struct Scaled
    {
        public int A;

        public int this[int x, int y] => A * 100 + 10 * x + y;
    }

    public struct ScaledHolder
    {
        public int Tag;

        public Scaled Auto { get; set; }
    }

    [GpuDeviceFunction]
    public static int Reset(ref Scaled cell)
    {
        cell.A = 9;
        return 1;
    }

    [GpuDeviceFunction]
    public static int ResetHolder(ref ScaledHolder holder)
    {
        holder.Auto = new Scaled { A = 8 };
        return 1;
    }

    // C# copies the receiver before the arguments, which may write it through alias, interfere with each other
    [GpuDeviceFunction]
    public static int IndexCopied(in Scaled cell, ref Scaled alias) => cell[Reset(ref alias), alias.A];

    // The value of an auto property is such a copy; arguments that write nothing the copy reads are sequenced as usual
    [GpuKernel]
    public static void CopiedReceiverInterferenceKernel(int[] output)
    {
        var cell = new Scaled { A = 2 };
        output[0] = IndexCopied(in cell, ref cell);
        var holder = new ScaledHolder { Auto = cell };
        output[1] = holder.Auto[ResetHolder(ref holder), holder.Auto.A];
        int i = 0;
        output[2] = holder.Auto[i++, i];
    }
}
