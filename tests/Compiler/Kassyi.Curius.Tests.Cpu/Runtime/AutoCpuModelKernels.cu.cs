using Kassyi.Curius.Core;
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
using Kassyi.Curius.Tests.DeviceLibrary;
#endif

namespace Kassyi.Curius.Tests.Cpu.Runtime;

// Kernels that the state machine cannot keep and that run on stacks with no switch set. The first two have a form that
// only the lowered state machine shows, so the analyzer reports nothing for them and only the generator moves the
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

    // An array of the thread, written before the barrier and read after it
    [GpuKernel]
    public static void ArrayAcrossBarrierKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int[] buffer = new int[4];
        for (int i = 0; i < 4; i++)
        {
            buffer[i] = t + i;
        }

        Gpu.SyncThreads();
        output[t] = buffer[0] + buffer[1] + buffer[2] + buffer[3];
    }

    // A function of another assembly that has only a stack form, and nothing else that a state machine cannot keep
    [GpuKernel]
    public static void StackOnlyImportKernel(int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = LibStackOnly.ReadBackAfterBarrier(output, t);
    }
#endif
}
