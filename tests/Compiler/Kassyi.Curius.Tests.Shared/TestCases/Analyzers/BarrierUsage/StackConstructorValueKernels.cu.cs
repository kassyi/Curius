using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public static partial class StackConstructorValueKernels
{
    public struct Box
    {
        public int Value;

        public Box(int[] log)
        {
            log[ThreadIndex.X] = 1;
            Value = 0;
        }
    }

    public ref struct RefBox
    {
        public int Value;

        public RefBox(int[] log)
        {
            log[ThreadIndex.X] = 1;
            Value = 0;
        }
    }

    public ref struct SpanBox
    {
        public int Value;
        public Span<int> Log;

        public SpanBox(int[] log)
        {
            log[ThreadIndex.X] = 1;
            Value = 0;
            Log = log;
        }
    }

    [GpuDeviceFunction]
    private static int Suspender(int[] cells)
    {
        Gpu.SyncThreads();
        return cells[0];
    }

    [GpuDeviceFunction]
    private static Box Make(int[] log) => new Box(log);

    // The test writes another value before the braces, and a statement that reads the mask in the place of the comment
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void Create(int[] a, int[] b)
    {
        // <first statement>
        b[ThreadIndex.X] = (new Box(a) { Value = Suspender(a) }).Value;
    }
}
