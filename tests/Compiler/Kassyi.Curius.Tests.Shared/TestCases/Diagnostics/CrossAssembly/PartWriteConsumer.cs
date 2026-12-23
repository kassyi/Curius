using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    [InlineArray(2)]
    public struct ConsumerCells
    {
        private int _element;
    }

    // The ref field keeps the CPU paths from keeping a changed parameter, so a change is reported
    public ref struct ConsumerCursor
    {
        public ref int Anchor;
        public ConsumerCells Cells;
    }

    public static partial class PartWriteKernels
    {
        // Changes only its own local: the span is an in parameter of the library function
        [GpuDeviceFunction]
        public static int ReadPart(ConsumerCursor read)
        {
            int total = 0;
            Span<int> cells = read.Cells;
            LibParts.AddFirst(in cells, ref total);
            Gpu.SyncThreads();
            return read.Cells[0] + total;
        }

        [GpuDeviceFunction]
        public static int ChangePart(ConsumerCursor changed)
        {
            LibParts.Increment(ref changed.Cells[0]);
            Gpu.SyncThreads();
            return changed.Cells[0];
        }

        [GpuKernel]
        public static void PartKernel(int[] data)
        {
            data[ThreadIndex.X] = ReadPart(new ConsumerCursor()) + ChangePart(new ConsumerCursor());
        }
    }
}
