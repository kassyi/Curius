using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cuda.Differential;

// A read of Warp.ActiveMask() in a branch of a function that a loop calls: the lanes that take the branch in one iteration
// must not be joined by lanes that take it in another. Slots: 0..3 the read at the start of the callee in iteration j,
// 4 the read in the branch that the lane takes in its last iteration
public static partial class WarpActiveMaskNestedCallableCudaKernels
{
    [GpuDeviceFunction]
    public static bool StepWithBranchRead(int i, int t, uint[] result)
    {
        result[t + 32 * i] = Warp.ActiveMask();
        if (i == (t & 3))
        {
            result[t + 128] = Warp.ActiveMask();
            return true;
        }

        return false;
    }

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool StepWithBranchReadNoInlining(int i, int t, uint[] result)
    {
        result[t + 32 * i] = Warp.ActiveMask();
        if (i == (t & 3))
        {
            result[t + 128] = Warp.ActiveMask();
            return true;
        }

        return false;
    }

    [GpuDeviceFunction]
    public static bool StepWithBranchReadOuter(int i, int t, uint[] result) => StepWithBranchRead(i, t, result);

    [GpuKernel]
    public static void ReadInBranchOfDeviceFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 4; i++)
        {
            if (StepWithBranchRead(i, t, result))
            {
                break;
            }
        }
    }

    [GpuKernel]
    public static void ReadInBranchOfLocalFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;

        bool Step(int i)
        {
            result[t + 32 * i] = Warp.ActiveMask();
            if (i == (t & 3))
            {
                result[t + 128] = Warp.ActiveMask();
                return true;
            }

            return false;
        }

        for (int i = 0; i < 4; i++)
        {
            if (Step(i))
            {
                break;
            }
        }
    }

    [GpuKernel]
    public static void ReadInBranchThroughTwoDeviceFunctionsKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 4; i++)
        {
            if (StepWithBranchReadOuter(i, t, result))
            {
                break;
            }
        }
    }

    [GpuKernel]
    public static void ReadInBranchOfNoInliningDeviceFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        for (int i = 0; i < 4; i++)
        {
            if (StepWithBranchReadNoInlining(i, t, result))
            {
                break;
            }
        }
    }

    // The function that the kernel loop calls has a loop of its own, and the read sits in a branch of the function that
    // loop calls. A lane leaves at iteration (t & 3) of the two loops together: iteration o * 2 + j of the pair. Slots as
    // in StepWithBranchRead, with i = o * 2 + j
    [GpuDeviceFunction]
    public static bool StepsWithBranchRead(int o, int t, uint[] result)
    {
        for (int j = 0; j < 2; j++)
        {
            if (StepWithBranchRead(o * 2 + j, t, result))
            {
                return true;
            }
        }

        return false;
    }

    [GpuKernel]
    public static void ReadInBranchOfDeviceFunctionCalledInLoopOfLoopingCallerKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        for (int o = 0; o < 2; o++)
        {
            if (StepsWithBranchRead(o, t, result))
            {
                break;
            }
        }
    }

    [GpuDeviceFunction]
    public static void ReadTwice(int t, uint[] result)
    {
        result[t] = Warp.ActiveMask();
        if (t < 64)
        {
            result[t + 32] = Warp.ActiveMask();
        }
    }

    // No loop around the call: every lane calls together, so the read of every lane holds the whole warp
    [GpuKernel]
    public static void DeviceFunctionCalledOutsideLoopsKernel(uint[] result)
    {
        ReadTwice(ThreadIndex.X, result);
    }

    // The same two reads written in the kernel: the control of DeviceFunctionCalledOutsideLoopsKernel, whose code must
    // not be larger
    [GpuKernel]
    public static void ActiveMaskOutsideLoopsKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        result[t] = Warp.ActiveMask();
        if (t < 64)
        {
            result[t + 32] = Warp.ActiveMask();
        }
    }
}
