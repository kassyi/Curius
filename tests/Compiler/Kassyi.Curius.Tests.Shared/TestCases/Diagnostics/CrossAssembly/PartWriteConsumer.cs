using System;
using Kassyi.Curius.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    // The span comes again with every resume, so a change of it is reported; the value beside it is kept
    public ref struct ConsumerCursor
    {
        public Span<int> Data;
        public int Position;
    }

    public static partial class PartWriteKernels
    {
        // Only reads the span: it is an in parameter of the library function
        [GpuDeviceFunction]
        public static int ReadPart(ConsumerCursor read)
        {
            int total = 0;
            LibParts.AddFirst(in read.Data, ref total);
            Gpu.SyncThreads();
            return read.Data[read.Position] + total;
        }

        [GpuDeviceFunction]
        public static int ChangePart(ConsumerCursor changed)
        {
            LibParts.Advance(ref changed.Data);
            Gpu.SyncThreads();
            return changed.Data[changed.Position];
        }

        // Changes the value, which the frame keeps
        [GpuDeviceFunction]
        public static int ChangeValue(ConsumerCursor kept)
        {
            LibParts.Increment(ref kept.Position);
            Gpu.SyncThreads();
            return kept.Data[kept.Position];
        }

        [GpuKernel]
        public static void PartKernel(int[] data)
        {
            data[ThreadIndex.X] = ReadPart(default) + ChangePart(default) + ChangeValue(default);
        }
    }
}
