using Kassyi.Curius.Core;
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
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

    // A switch on a Nullable that holds a barrier, which the state machine does not split
    [GpuKernel]
    public static void NullableSwitchKernel(int[] output)
    {
        int t = ThreadIndex.X;
        int? value = t % 2 == 0 ? t : null;
        output[t] = t;
        int other = 0;
        switch (value)
        {
            case null:
                Gpu.SyncThreads();
                other = -output[t ^ 1];
                break;
            default:
                Gpu.SyncThreads();
                other = output[t ^ 1] + 100;
                break;
        }

        Gpu.SyncThreads();
        output[t] = other;
    }
#endif
}
