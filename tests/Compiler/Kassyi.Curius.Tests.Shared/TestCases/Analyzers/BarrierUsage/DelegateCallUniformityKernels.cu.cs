using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

// A barrier under a condition that a call through a delegate makes thread-variant, or leaves uniform
public static partial class DelegateCallUniformityKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void WrittenByCallKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        k = n;
        set();
        if (k > 0) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The write after the call is the same in every thread
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UniformAfterCallKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        set();
        k = n;
        if (k > 0)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The delegate that is called does not write k; the one that does is not called
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void OtherDelegateCalledKernel(int[] buffer, int n)
    {
        int k = 0;
        int j = 0;
        Action set = () => k = ThreadIndex.X;
        Action other = () => j = ThreadIndex.X;
        k = n;
        other();
        if (k > 0)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k + j;
    }

    // What the body writes is the same in every thread
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UniformBodyKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () =>
        {
            int own = ThreadIndex.X;
            own = n;
            k = own;
        };
        set();
        if (k > 0)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The value j has at the call is thread-variant; where the lambda is created it is uniform, and so is k there
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReadsValueAtCallKernel(int[] buffer, int n)
    {
        int j = n;
        int k = n;
        Action copy = () => k = j;
        if (k > 0)
        {
            Gpu.SyncThreads(); // not reported
        }

        j = ThreadIndex.X;
        copy();
        if (k > 0) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The branch in the body is on a value that is thread-variant only at the call
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void BranchInBodyKernel(int[] buffer, int n)
    {
        int j = n;
        int k = 0;
        Action set = () =>
        {
            if (j > 3)
            {
                k = 5;
            }
        };
        k = n;
        j = ThreadIndex.X;
        set();
        if (k > 0) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The body writes what the call passes
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void WritesArgumentKernel(int[] buffer, int n)
    {
        int k = 0;
        Action<int> set = value => k = value;
        k = n;
        set(ThreadIndex.X);
        if (k > 0) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    [GpuDeviceFunction]
    private static int GetOwnIndex() => ThreadIndex.X;

    // A method group returns what the method returns
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void MethodGroupResultKernel(int[] buffer)
    {
        Func<int> read = GetOwnIndex;
        int k = read();
        if (k > 0) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    [GpuDeviceFunction]
    private static void RunWhen(Action action, bool condition)
    {
        if (condition)
        {
            action();
        }
    }

    // The device function calls the delegate in some threads only
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void CalledByPartOfBlockKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        k = n;
        RunWhen(set, ThreadIndex.X > 3);
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // Every thread takes the same branch in the device function
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void CalledByWholeBlockKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        k = n;
        RunWhen(set, n > 3);
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // Holds no delegate, so only the assigned value shows that the setter may run one
    public partial struct AssignedRunner
    {
        public bool IsOpen;

        public Action Assigned
        {
            set
            {
                if (IsOpen)
                {
                    value();
                }
            }
        }
    }

    // A setter runs the delegate it is assigned
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SetterRunsValueKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        var runner = new AssignedRunner { IsOpen = ThreadIndex.X > 3 };
        k = n;
        runner.Assigned = set;
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The context parameter of an unrolled body is another name for k
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UnrolledContextKernel(int[] buffer, int n)
    {
        int k = n;
        Gpu.ForUnroll(ref k, 0, 4, static (ref int context, int i) => { context += ThreadIndex.X; });
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // What the unrolled body adds is the same in every thread
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UniformUnrolledContextKernel(int[] buffer, int n)
    {
        int k = n;
        Gpu.ForUnroll(ref k, 0, 4, static (ref int context, int i) => { context += i; });
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The context is a ref local bound to k
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void RefLocalContextKernel(int[] buffer, int n)
    {
        int k = n;
        ref int r = ref k;
        Gpu.ForUnroll(ref r, 0, 4, static (ref int context, int i) => { context += ThreadIndex.X; });
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The same, where every thread adds the same
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UniformRefLocalContextKernel(int[] buffer, int n)
    {
        int k = n;
        ref int r = ref k;
        Gpu.ForUnroll(ref r, 0, 4, static (ref int context, int i) => { context += i; });
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The threads pass different variables
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ConditionalContextKernel(int[] buffer, int n)
    {
        int low = n;
        int high = n + 1;
        int k = 0;
        Gpu.ForUnroll(ref (ThreadIndex.X > 3 ? ref high : ref low), 0, 4, (ref int context, int i) => { k = context; });
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // Every thread passes the same variable, and adds the same
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UniformConditionalContextKernel(int[] buffer, int n)
    {
        int k = n;
        int other = 0;
        Gpu.ForUnroll(ref (n > 3 ? ref k : ref other), 0, 4, static (ref int context, int i) => { context += i; });
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The getter returns another element to each thread
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void GetterContextKernel(int[] own, int[] buffer, int n)
    {
        int k = 0;
        var cells = new LaneCellsCase { Data = own };
        Gpu.ForUnroll(ref cells.Cell, 0, 4, (ref int context, int i) => { k = context; });
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // k is written under its own name after its address is taken
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void PointerContextKernel(int[] buffer, int n)
    {
        int k = 0;
        int v = n;
        int* p = &v;
        v = ThreadIndex.X;
        Gpu.ForUnroll(ref *p, 0, 1, (ref int context, int i) => { k = context; });
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // A uniform write through the context leaves the memory of input alone
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ConditionalContextLeavesMemoryKernel(int[] input, int[] buffer, int n)
    {
        int k = n;
        int other = 0;
        Gpu.ForUnroll(ref (n > 3 ? ref k : ref other), 0, 4, static (ref int context, int i) => { context += i; });
        if (input[n] > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    [GpuDeviceFunction]
    public static int Lane() => ThreadIndex.X;
}

public partial struct LaneCellsCase
{
    public int[] Data;

    public ref int Cell => ref Data[DelegateCallUniformityKernels.Lane()];
}
