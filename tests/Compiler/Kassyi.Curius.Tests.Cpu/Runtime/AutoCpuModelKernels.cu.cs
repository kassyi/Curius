using Kassyi.Curius.Core;
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
using System;
using Kassyi.Curius.Tests.DeviceLibrary;
#endif

namespace Kassyi.Curius.Tests.Cpu.Runtime;

// Kernels that the state machine cannot keep and that run on stacks with no switch set. The first has a form that
// only the lowered state machine shows, so the analyzer reports nothing for it and only the generator moves the
// kernel. Each thread works on its own elements
[SkipSnapshotConsistency("Built only where the kernels run on CPU stacks; the state machine would reject it")]
public static partial class AutoCpuModelKernels
{
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
    // A ref local rebound with = ref before the barrier
    [GpuKernel]
    public static void ReboundRefLocalKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int x = t;
        int y = t + 1;
        ref int alias = ref x;
        alias = ref y;
        alias += 1;
        Gpu.SyncThreads();
        output[t] = (x * 100) + y;
    }

    // A function of another assembly that has only a stack form, and nothing else that a state machine cannot keep
    [GpuKernel]
    public static void StackOnlyImportKernel(int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = LibStackOnly.ReadBackAfterBarrier(output, t);
    }

    public ref struct OutputView
    {
        public Span<int> Cells;
    }

    [GpuDeviceFunction]
    private static int ReadNextAfterBarrier(OutputView view, int t)
    {
        view.Cells[t] = t + 1;
        Gpu.SyncThreads();
        return view.Cells[(t + 1) % BlockDimension.X];
    }

    [GpuDeviceFunction]
    private static int ReadNextAfterBarrier(Span<int> cells, int t)
    {
        Gpu.SyncThreads();
        return cells[(t + 1) % BlockDimension.X];
    }

    // The function reads the ref struct value of its argument after the barrier, and nothing else needs a stack
    [GpuKernel]
    public static void RefStructValueArgumentKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int next = ReadNextAfterBarrier(new OutputView { Cells = output }, t);
        Gpu.SyncThreads();
        output[t] = next;
    }

    [GpuKernel]
    public static void SpanValueArgumentKernel(int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = t + 1;
        int next = ReadNextAfterBarrier(output.AsSpan(), t);
        Gpu.SyncThreads();
        output[t] = next;
    }
#endif
}
