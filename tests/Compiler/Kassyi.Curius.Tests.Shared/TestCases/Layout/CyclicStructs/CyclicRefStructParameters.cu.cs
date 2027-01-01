using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Layout.CyclicStructs;

// Structs that hold themselves (CS0523) beside a reference inside ref struct parameters that cross a barrier
[SkipSnapshotConsistency("Analyzer test case: CyclicStructLayoutTests")]
public static unsafe partial class CyclicRefStructParameters
{
    public struct Cyc
    {
        public Cyc Inner;
        public int X;
        public int[] Items;
    }

    public struct Left
    {
        public Right Other;
        public int X;
        public int[] Items;
    }

    public struct Right
    {
        public Left Other;
        public int[] Items;
    }

    public struct G<T>
    {
        public G<G<T>> Inner;
        public int X;
        public int[] Items;
    }

    public ref struct Self
    {
        public Cyc Part;
        public Span<int> Data;
    }

    public ref struct Mutual
    {
        public Left Part;
        public Span<int> Data;
    }

    public ref struct Growing
    {
        public G<int> Part;
        public Span<int> Data;
    }

    // The managed code of another class cannot name the type of the field, so only the native code searches it
    public ref partial struct Hidden
    {
        private struct Secret
        {
            public Secret Inner;
            public int X;
            public int[] Items;
        }

        private Secret _part;
        public Span<int> Data;

        [GpuDeviceFunction]
        public readonly int Get() => _part.X;
    }

    // Numbers only: the frame can keep the part, and the walks over its members go into the member that runs itself on
    // its own field
    public partial struct Numbers
    {
        public Numbers Inner;
        public int X;

        [GpuDeviceFunction]
        public void Clear()
        {
            X = 0;
            Inner.Clear();
        }
    }

    public ref struct WithNumbers
    {
        public Numbers Part;
        public Span<int> Data;
        public ref int Anchor;
    }

    [GpuDeviceFunction]
    public static int ReadSelf(Self c)
    {
        Gpu.SyncThreads();
        return c.Part.X;
    }

    [GpuDeviceFunction]
    public static int ReadMutual(Mutual c)
    {
        Gpu.SyncThreads();
        return c.Part.X;
    }

    [GpuDeviceFunction]
    public static int ReadGrowing(Growing c)
    {
        Gpu.SyncThreads();
        return c.Part.X;
    }

    [GpuDeviceFunction]
    public static int ReadHidden(Hidden c)
    {
        Gpu.SyncThreads();
        return c.Get();
    }

    [GpuDeviceFunction]
    public static int ReadNumbers(WithNumbers c)
    {
        Gpu.SyncThreads();
        return c.Part.X;
    }

    // The callee gets the ref field of the argument again, so the search for a later change follows the variable
    [GpuDeviceFunction]
    public static int PassNumbers(WithNumbers c)
    {
        c.Part.Clear();
        return ReadNumbers(c) + c.Part.X;
    }

    [GpuKernel]
    public static void CyclicParametersKernel(int[] output)
    {
        output[0] = ReadSelf(default) + ReadMutual(default) + ReadGrowing(default) + ReadHidden(default) +
                    PassNumbers(default);
    }
}
