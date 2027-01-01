using Kassyi.Curius.Core;

namespace StructMemberBarrierLibrary;

public partial struct LibSlot
{
    public int[] Shared;
    public int Thread;

    public readonly int Neighbor
    {
        [GpuDeviceFunction]
        get
        {
            Shared[Thread] = Thread;
            Gpu.SyncThreads();
            return Shared[(Thread + 1) & 31];
        }
    }

    public readonly int Forwarded => Neighbor + 1;

    public readonly int Doubled => Thread * 2;

    public static explicit operator int(LibSlot slot) => slot.Neighbor + 2;
}
