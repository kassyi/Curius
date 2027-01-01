#nullable enable
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The scratch cells of one GPU thread and of its neighbor: each member writes the cell of the thread, waits, and reads
/// the cell of the neighbor. The value is wrong when the member does not wait.
/// </summary>
public partial struct NeighborCells
{
    /// <summary>The number of threads of a block.</summary>
    public const int Threads = 64;

    public int[] Scratch;
    public int Block;
    public int Thread;
    public int Stored;

    public readonly int Neighbor
    {
        [GpuDeviceFunction]
        get
        {
            Scratch[Block + Thread] = Thread * 3 + 1;
            Gpu.SyncThreads();
            return Scratch[Block + (Thread + 1) % Threads];
        }
    }

    // Waits in the getter that it calls
    public readonly int NeighborPlusThousand
    {
        [GpuDeviceFunction]
        get => Neighbor + 1000;
    }

    public int Exchanged
    {
        [GpuDeviceFunction]
        readonly get => Stored;

        [GpuDeviceFunction]
        set
        {
            Scratch[Block + Thread] = value;
            Gpu.SyncThreads();
            Stored = Scratch[Block + (Thread + 1) % Threads];
        }
    }

    public readonly int this[int offset]
    {
        [GpuDeviceFunction]
        get
        {
            Scratch[Block + Thread] = Thread + offset;
            Gpu.SyncThreads();
            return Scratch[Block + (Thread + 1) % Threads];
        }
    }

    // The members without [GpuDeviceFunction] wait in the getter that they call
    public readonly int Forwarded => Neighbor + 2000;

    public int ForwardedSetter
    {
        readonly get => Stored;
        set => Stored = value + Neighbor;
    }

    public static explicit operator long(NeighborCells cells) => cells.Neighbor + 3000;

    [GpuDeviceFunction]
    public static implicit operator int(NeighborCells cells) => cells[50];

    // True for the threads whose neighbor has an odd index
    [GpuDeviceFunction]
    public static bool operator true(NeighborCells cells) => (cells[0] & 1) != 0;

    [GpuDeviceFunction]
    public static bool operator false(NeighborCells cells) => (cells[0] & 1) == 0;
}

/// <summary>A struct whose constructor, which has no attribute, waits in a getter.</summary>
public partial struct NeighborAtStart
{
    public int Value;

    public NeighborAtStart(NeighborCells cells)
    {
        Value = cells.Neighbor + 4000;
    }
}

/// <summary>
/// The struct of two kernels on different CPU models and of no device function, so that the module takes its definition
/// from the kernel that comes first. The state machine kernel comes first and does not call the getter that waits.
/// </summary>
public partial struct TwoModelCells
{
    public int[] Scratch;
    public int Cell;
    public int Next;

    public readonly int Waiting
    {
        [GpuDeviceFunction]
        get
        {
            Gpu.SyncThreads();
            return Scratch[Next];
        }
    }
}

/// <summary>Holds a struct of another assembly and reaches its barrier through a member of this assembly.</summary>
public partial struct LocalOverImported
{
    public LibWaitingCells Cells;

    public readonly int Neighbor => Cells.Neighbor + 2000;
}

[SkipSnapshotConsistency("Verified by StructMemberBarrierDifferentialTests on the managed, native and CUDA paths")]
public static partial class StructMemberBarrierDifferentialKernels
{
    // The member of the other assembly is called only here, not in the kernel
    [GpuDeviceFunction]
    private static int ReadImportedNeighbor(LibWaitingCells cells) => cells.Neighbor + 3000;

    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void FirstModelKernel(int[] scratch, int[] dst)
    {
        int start = BlockIndex.X * NeighborCells.Threads;
        TwoModelCells cells = default;
        cells.Scratch = scratch;
        cells.Cell = start + ThreadIndex.X;
        cells.Next = start + (ThreadIndex.X + 1) % NeighborCells.Threads;
        scratch[cells.Cell] = ThreadIndex.X + 3;
        Gpu.SyncThreads();
        dst[cells.Cell] = scratch[cells.Next];
    }

    [GpuKernel]
    public static void SecondModelKernel(int[] scratch, int[] dst)
    {
        int start = BlockIndex.X * NeighborCells.Threads;
        TwoModelCells cells = default;
        cells.Scratch = scratch;
        cells.Cell = start + ThreadIndex.X;
        cells.Next = start + (ThreadIndex.X + 1) % NeighborCells.Threads;
        scratch[cells.Cell] = ThreadIndex.X + 3;
        dst[cells.Cell] = cells.Waiting;
    }

    [GpuDeviceFunction]
    private static int ReadNeighbor(int[] scratch)
    {
        NeighborCells cells = default;
        cells.Scratch = scratch;
        cells.Block = BlockIndex.X * NeighborCells.Threads;
        cells.Thread = ThreadIndex.X;
        return cells.Neighbor + 5;
    }

    // One kind of member in each column; the barrier between two columns keeps a thread from overwriting its cell
    // before the neighbor has read it
    [GpuKernel]
    public static void MemberKindsKernel(int[] scratch, int[] dst)
    {
        int col = (BlockIndex.X * NeighborCells.Threads + ThreadIndex.X) * 6;
        NeighborCells cells = default;
        cells.Scratch = scratch;
        cells.Block = BlockIndex.X * NeighborCells.Threads;
        cells.Thread = ThreadIndex.X;
        dst[col + 0] = cells.Neighbor;
        Gpu.SyncThreads();
        cells.Exchanged = ThreadIndex.X * 2 + 9;
        dst[col + 1] = cells.Exchanged;
        Gpu.SyncThreads();
        dst[col + 2] = cells[7];
        Gpu.SyncThreads();
        int converted = cells;
        dst[col + 3] = converted;
        Gpu.SyncThreads();
        dst[col + 4] = cells ? 1 : 2;
        Gpu.SyncThreads();
        dst[col + 5] = cells.NeighborPlusThousand;
    }

    // The members are the only barriers of this kernel: without them it would wait nowhere
    [GpuKernel]
    public static void OnlyMemberKernel(int[] scratch, int[] dst)
    {
        int t = BlockIndex.X * NeighborCells.Threads + ThreadIndex.X;
        NeighborCells cells = default;
        cells.Scratch = scratch;
        cells.Block = BlockIndex.X * NeighborCells.Threads;
        cells.Thread = ThreadIndex.X;
        dst[t] = cells.Neighbor;
    }

    // As OnlyMemberKernel, through a getter without [GpuDeviceFunction]
    [GpuKernel]
    public static void OnlyForwardedKernel(int[] scratch, int[] dst)
    {
        int t = BlockIndex.X * NeighborCells.Threads + ThreadIndex.X;
        NeighborCells cells = default;
        cells.Scratch = scratch;
        cells.Block = BlockIndex.X * NeighborCells.Threads;
        cells.Thread = ThreadIndex.X;
        dst[t] = cells.Forwarded;
    }

    [GpuKernel]
    public static void ForwardingKindsKernel(int[] scratch, int[] dst)
    {
        int col = (BlockIndex.X * NeighborCells.Threads + ThreadIndex.X) * 4;
        NeighborCells cells = default;
        cells.Scratch = scratch;
        cells.Block = BlockIndex.X * NeighborCells.Threads;
        cells.Thread = ThreadIndex.X;
        dst[col + 0] = cells.Forwarded;
        Gpu.SyncThreads();
        cells.ForwardedSetter = 20;
        dst[col + 1] = cells.Stored;
        Gpu.SyncThreads();
        dst[col + 2] = (int)(long)cells;
        Gpu.SyncThreads();
        dst[col + 3] = new NeighborAtStart(cells).Value;
    }

    // As OnlyMemberKernel, with a struct of another assembly
    [GpuKernel]
    public static void OnlyImportedKernel(int[] scratch, int[] dst)
    {
        int start = BlockIndex.X * NeighborCells.Threads;
        LibWaitingCells cells = default;
        cells.Scratch = scratch;
        cells.Cell = start + ThreadIndex.X;
        cells.Next = start + (ThreadIndex.X + 1) % NeighborCells.Threads;
        cells.Value = ThreadIndex.X + 3;
        dst[cells.Cell] = cells.Neighbor;
    }

    [GpuKernel]
    public static void OnlyImportedForwardedKernel(int[] scratch, int[] dst)
    {
        int start = BlockIndex.X * NeighborCells.Threads;
        LibWaitingCells cells = default;
        cells.Scratch = scratch;
        cells.Cell = start + ThreadIndex.X;
        cells.Next = start + (ThreadIndex.X + 1) % NeighborCells.Threads;
        cells.Value = ThreadIndex.X + 3;
        dst[cells.Cell] = cells.Forwarded;
    }

    [GpuKernel]
    public static void OnlyImportedInMemberKernel(int[] scratch, int[] dst)
    {
        int start = BlockIndex.X * NeighborCells.Threads;
        LocalOverImported local = default;
        local.Cells.Scratch = scratch;
        local.Cells.Cell = start + ThreadIndex.X;
        local.Cells.Next = start + (ThreadIndex.X + 1) % NeighborCells.Threads;
        local.Cells.Value = ThreadIndex.X + 3;
        dst[start + ThreadIndex.X] = local.Neighbor;
    }

    [GpuKernel]
    public static void OnlyImportedInFunctionKernel(int[] scratch, int[] dst)
    {
        int start = BlockIndex.X * NeighborCells.Threads;
        LibWaitingCells cells = default;
        cells.Scratch = scratch;
        cells.Cell = start + ThreadIndex.X;
        cells.Next = start + (ThreadIndex.X + 1) % NeighborCells.Threads;
        cells.Value = ThreadIndex.X + 3;
        dst[cells.Cell] = ReadImportedNeighbor(cells);
    }

    [GpuKernel]
    public static void PlacesKernel(int[] scratch, int[] dst)
    {
        int col = (BlockIndex.X * NeighborCells.Threads + ThreadIndex.X) * 6;
        NeighborCells cells = default;
        cells.Scratch = scratch;
        cells.Block = BlockIndex.X * NeighborCells.Threads;
        cells.Thread = ThreadIndex.X;
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            sum += cells.Neighbor * (i + 1);
            Gpu.SyncThreads();
        }

        dst[col + 0] = sum;
        dst[col + 1] = ReadNeighbor(scratch);
        Gpu.SyncThreads();

        cells.Stored = 4;
        cells.Exchanged += ThreadIndex.X;
        dst[col + 2] = cells.Stored;
        Gpu.SyncThreads();

        NeighborCells? nullable = cells;
        dst[col + 3] = nullable?.Neighbor ?? 6;
        Gpu.SyncThreads();

        int Local(NeighborCells local) => local.Neighbor + 1;
        dst[col + 4] = Local(cells);
        Gpu.SyncThreads();

        if (cells)
        {
            dst[col + 5] = 1;
        }
        else
        {
            dst[col + 5] = 2;
        }
    }

    // The struct of the kernels above, on the state machine: it calls no member that waits
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void SharedStructKernel(int[] scratch, int[] dst)
    {
        int t = BlockIndex.X * NeighborCells.Threads + ThreadIndex.X;
        NeighborCells cells = default;
        cells.Scratch = scratch;
        cells.Block = BlockIndex.X * NeighborCells.Threads;
        cells.Thread = ThreadIndex.X;
        cells.Scratch[cells.Block + cells.Thread] = cells.Thread + 3;
        Gpu.SyncThreads();
        dst[t] = scratch[cells.Block + (cells.Thread + 1) % NeighborCells.Threads];
    }
}
