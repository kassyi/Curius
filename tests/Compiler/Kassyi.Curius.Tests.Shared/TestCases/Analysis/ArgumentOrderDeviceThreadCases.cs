// GPU members that read what another thread changes, or that meet other threads
// F_: the body of a device function. C_: whether the first argument of Two takes a temporary. A_: whether the target
// of a simple assignment does
using System;
using System.Collections.Generic;
using System.Linq;
using Kassyi.Curius.Core;

namespace ArgumentOrderCases;
public static unsafe partial class Cases
{
    public struct Mail
    {
        public volatile int Ready;
        public int Data;
        public volatile int Reader;
        public long L;
        public volatile int* Ptr;
        public volatile bool Flag;
        public ulong Bar;
        public uint U;
    }

    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;
    [GpuDeviceFunction]
    static int C_ClockA(int* p) => Two((int)Gpu.Clock(), p[0]);
    [GpuDeviceFunction]
    static int C_Clock64A(int* p) => Two((int)Gpu.Clock64(), p[0]);
    [GpuDeviceFunction]
    static int C_Clock64B(int* p) => Two(p[0], (int)Gpu.Clock64());
    [GpuDeviceFunction]
    static int C_AtAddA(Mail* m, int* p) => Two(Gpu.AtomicAdd(ref m->Data, 1), p[0]);
    [GpuDeviceFunction]
    static int C_AtAddB(Mail* m, int* p) => Two(p[0], Gpu.AtomicAdd(ref m->Data, 1));
    [GpuDeviceFunction]
    static int C_FenceA(int* p) => Two(F_Fence(), p[0]);
    [GpuDeviceFunction]
    static int C_SyncTA(int* p) => Two(F_SyncT(), p[0]);
    [GpuDeviceFunction]
    static int C_ShflA(int v, int* p) => Two(Warp.ShuffleSync(0xffffffffu, v, 0), p[0]);
    [GpuDeviceFunction]
    static int C_BallotA(int v, int* p) => Two((int)Warp.BallotSync(0xffffffffu, v != 0), p[0]);
    [GpuDeviceFunction]
    static int C_MatchAnyA(int v, int* p) => Two((int)Gpu.MatchAnySync(0xffffffffu, v), p[0]);
    [GpuDeviceFunction]
    static int C_TidxA(int* p) => Two(ThreadIndex.X, p[0]);
    [GpuDeviceFunction]
    static int C_BidxA(int* p) => Two(BlockIndex.X, p[0]);
}
