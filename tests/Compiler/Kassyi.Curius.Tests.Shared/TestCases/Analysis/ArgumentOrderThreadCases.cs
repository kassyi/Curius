// Library members that read what another thread changes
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

    public struct Lk
    {
        public System.Threading.SpinLock L;
        public int Data;
    }

    [GpuDeviceFunction]
    static int Two(int a, int b) => a * 1000 + b;
    [GpuDeviceFunction]
    static int TIn(in int a) => a;
    [GpuDeviceFunction]
    static int TInL(in long a) => (int)a;
    [GpuDeviceFunction]
    static int C_VolA(Mail* m, int* p) => Two(m->Ready, p[0]);
    [GpuDeviceFunction]
    static int C_VolB(Mail* m, int* p) => Two(p[0], m->Ready);
    [GpuDeviceFunction]
    static int C_VolDataA(Mail* m) => Two(m->Ready, m->Data);
    [GpuDeviceFunction]
    static int C_VolLocalA(Mail* m, int v) => Two(m->Ready, v);
    [GpuDeviceFunction]
    static int C_VolReadA(Mail* m, int* p) => Two(System.Threading.Volatile.Read(ref m->Data), p[0]);
    [GpuDeviceFunction]
    static int C_VolReadB(Mail* m, int* p) => Two(p[0], System.Threading.Volatile.Read(ref m->Data));
    [GpuDeviceFunction]
    static int C_VolReadLA(Mail* m, int* p) => Two((int)System.Threading.Volatile.Read(ref m->L), p[0]);
    [GpuDeviceFunction]
    static int C_VolReadLB(Mail* m, int* p) => Two(p[0], (int)System.Threading.Volatile.Read(ref m->L));
    [GpuDeviceFunction]
    static int C_VolReadLocalA(int v, int* p) => Two(System.Threading.Volatile.Read(ref v), p[0]);
    [GpuDeviceFunction]
    static int C_IlkReadA(Mail* m, int* p) => Two((int)System.Threading.Interlocked.Read(ref m->L), p[0]);
    [GpuDeviceFunction]
    static int C_IlkReadB(Mail* m, int* p) => Two(p[0], (int)System.Threading.Interlocked.Read(ref m->L));
    [GpuDeviceFunction]
    static int F_IlkBarrier()
    {
        System.Threading.Interlocked.MemoryBarrier();
        return 1;
    }

    [GpuDeviceFunction]
    static int C_IlkBarrierA(int* p) => Two(F_IlkBarrier(), p[0]);
    [GpuDeviceFunction]
    static int C_IlkBarrierB(int* p) => Two(p[0], F_IlkBarrier());
    [GpuDeviceFunction]
    static int C_CancelA(System.Threading.CancellationToken ct, int* p) => Two(ct.IsCancellationRequested ? 1 : 0, p[0]);
    [GpuDeviceFunction]
    static int C_MreSetA(System.Threading.ManualResetEventSlim e, int* p) => Two(e.IsSet ? 1 : 0, p[0]);
    [GpuDeviceFunction]
    static int C_SemCountA(System.Threading.SemaphoreSlim e, int* p) => Two(e.CurrentCount, p[0]);
    [GpuDeviceFunction]
    static int C_SwStampA(int* p) => Two((int)System.Diagnostics.Stopwatch.GetTimestamp(), p[0]);
    [GpuDeviceFunction]
    static int C_TickA(int* p) => Two(System.Environment.TickCount, p[0]);
    [GpuDeviceFunction]
    static int C_Tick64A(int* p) => Two((int)System.Environment.TickCount64, p[0]);
    [GpuDeviceFunction]
    static int F_Tick() => System.Environment.TickCount;
    [GpuDeviceFunction]
    static int F_Vol(Mail* m) => m->Ready;
    [GpuDeviceFunction]
    static int F_VolRead(Mail* m) => System.Threading.Volatile.Read(ref m->Data);
    [GpuDeviceFunction]
    static int F_IlkRead(Mail* m) => (int)System.Threading.Interlocked.Read(ref m->L);
}
