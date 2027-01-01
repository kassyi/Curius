using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Layout.CyclicStructs;

// A function without a body takes a reference into a ref struct parameter and returns a struct that
// holds itself (CS0523)
[SkipSnapshotConsistency("Analyzer test case: CyclicStructLayoutTests")]
public static partial class CyclicStructFromExternFunction
{
    public struct Numbers
    {
        public Numbers Inner;
        public int X;
    }

    public ref struct Cursor
    {
        public Span<int> Data;
        public ref int Anchor;
        public byte Raw;
    }

    [DllImport("native")]
    private static extern Numbers Load(ref byte source);

    [GpuDeviceFunction]
    public static int Read(Cursor c)
    {
        Gpu.SyncThreads();
        return c.Raw;
    }

    [GpuDeviceFunction]
    public static int Pass(Cursor c)
    {
        c.Raw = 1;
        var read = Load(ref c.Raw);
        return Read(c) + c.Raw + read.X;
    }

    [GpuKernel]
    public static void ExternFunctionKernel(int[] output)
    {
        output[0] = Pass(default);
    }
}
