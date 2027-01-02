using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>
/// A struct whose getters wait at a block barrier: the kernels of another assembly see no body of them, only what the
/// record of the struct lists.
/// </summary>
public partial struct LibWaitingCells
{
    /// <summary>The cells of all threads.</summary>
    public int[] Scratch;

    /// <summary>The cell of the thread.</summary>
    public int Cell;

    /// <summary>The cell of the neighbor of the thread.</summary>
    public int Next;

    /// <summary>The value that the thread writes to its cell.</summary>
    public int Value;

    /// <summary>Writes the cell of the thread, waits, and reads the cell of the neighbor.</summary>
    public readonly int Neighbor
    {
        [GpuDeviceFunction]
        get
        {
            Scratch[Cell] = Value;
            Gpu.SyncThreads();
            return Scratch[Next];
        }
    }

    /// <summary>Waits in <see cref="Neighbor"/>, without an attribute of its own.</summary>
    public readonly int Forwarded => Neighbor + 1000;
}
