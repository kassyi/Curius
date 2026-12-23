using Kassyi.Curius.Core;

namespace StackBodyPairCases;

// Two out arguments of one call that splits, in the right operand of && inside a switch section of a kernel that
// reaches Warp.ActiveMask(): the body lowered for the stacks moves both locals in front of the same statement of the
// section
[SkipSnapshotConsistency("Input for ManagedStackModelGeneratorTests")]
public static partial class PairKernels
{
    [GpuDeviceFunction]
    private static bool TryPair(int tid, out uint m, out uint n)
    {
        m = 0u;
        n = 0u;
        if (tid % 2 == 0)
        {
            m = Warp.ActiveMask();
            n = 7u;
            return true;
        }

        return false;
    }

    [GpuKernel]
    public static void PairInSwitchSectionKernel(uint[] result)
    {
        int tid = ThreadIndex.X;
        switch (tid % 2)
        {
            case 0:
                if (tid > 1 && TryPair(tid, out uint a, out uint b))
                {
                    result[tid] = a + b;
                }

                break;
            default:
                break;
        }

        result[tid] |= Warp.ActiveMask() << 8;
    }
}
