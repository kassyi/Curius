using System;
using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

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

    // The context is the ref parameter of a local function, and the variable is written under its own name
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReferenceParameterContextKernel(int[] buffer, int n)
    {
        int k = 0;
        int v = n;
        Read(ref v);
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;

        void Read(ref int q)
        {
            v = ThreadIndex.X;
            Gpu.ForUnroll(ref q, 0, 1, (ref int context, int i) => { k = context; });
        }
    }

    // The other way round: the context is the variable, which is written through the ref parameter
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void VariableContextKernel(int[] buffer, int n)
    {
        int k = 0;
        int v = n;
        Read(ref v);
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;

        void Read(ref int q)
        {
            q = ThreadIndex.X;
            Gpu.ForUnroll(ref v, 0, 1, (ref int context, int i) => { k = context; });
        }
    }

    // What the unrolled body adds through the ref parameter of a local function is the same in every thread
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UniformParameterContextKernel(int[] buffer, int n)
    {
        int k = n;
        Add(ref k);
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;

        static void Add(ref int sum)
        {
            Gpu.ForUnroll(ref sum, 0, 4, static (ref int context, int i) => { context += i; });
        }
    }

    // The unrolled body reads the context in a condition and through a local, and every thread writes the same
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void UniformBranchContextKernel(int[] buffer, int n)
    {
        int k = n;
        Gpu.ForUnroll(ref k, 0, 4, static (ref int context, int i) =>
        {
            int next = context + 1;
            if (i > context)
            {
                context = next;
            }
        });
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The same, where the condition differs between the threads
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void VariantBranchContextKernel(int[] buffer, int n)
    {
        int k = n;
        Gpu.ForUnroll(ref k, 0, 4, static (ref int context, int i) =>
        {
            if (i > ThreadIndex.X)
            {
                context = 5;
            }
        });
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The recursive call of a local function writes the captured variable
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void RecursiveWriteKernel(int[] buffer, int n)
    {
        int k = n;
        Store(0, 1);
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;

        void Store(int value, int depth)
        {
            k = value;
            if (depth > 0)
            {
                Store(ThreadIndex.X, depth - 1);
            }
        }
    }

    // A recursive function that writes only its own variables changes no captured one
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void RecursiveReadKernel(int[] buffer, int n)
    {
        int k = n;
        buffer[ThreadIndex.X] = Count(3);
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;

        int Count(int depth)
        {
            int own = depth + k;
            return depth > 0 ? own + Count(depth - 1) : own;
        }
    }

    // Both values are read before the first variable is written
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SwapKernel(int[] buffer, int n)
    {
        int a = ThreadIndex.X;
        int k = n;
        (a, k) = (k, a);
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The variable that receives the uniform value is uniform after the exchange
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SwapUniformKernel(int[] buffer, int n)
    {
        int k = ThreadIndex.X;
        int b = n;
        (k, b) = (b, k);
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The unrolled body adds the same in every thread through the ref parameter of a device function
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void DeviceParameterContextKernel(int[] buffer, int n)
    {
        int k = n;
        AddIndices(ref k);
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // The same, where each thread adds its own index
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void VariantDeviceParameterContextKernel(int[] buffer, int n)
    {
        int k = n;
        AddLanes(ref k);
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // A compound assignment runs the setter with a delegate that is no operand of its own
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SetterRunsCombinedValueKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        var runner = new ReadableRunner { IsOpen = ThreadIndex.X > 3 };
        k = n;
        runner.Assigned += set;
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // A deconstruction assigns the delegate through the setter
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SetterRunsDeconstructedValueKernel(int[] buffer, int n)
    {
        int k = 0;
        int other;
        Action set = () => k = 5;
        var runner = new AssignedRunner { IsOpen = ThreadIndex.X > 3 };
        k = n;
        (runner.Assigned, other) = (set, n);
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k + other;
    }

    // The target is captured before the branches of the value
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SetterRunsConditionalValueKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        Action clear = () => k = 6;
        var runner = new AssignedRunner { IsOpen = ThreadIndex.X > 3 };
        k = n;
        runner.Assigned = n > 7 ? set : clear;
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The filter passes another number of elements to the selector in each thread, which only the value j has at the call
    // shows; every call of the selector writes the same
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SelectorCallCountKernel(int[] input, int[] buffer, int n)
    {
        int k = 0;
        int j = n;
        var query = input.AsStackEnumerable().Where(x => x > j).Select(x =>
        {
            k = 5;
            return x;
        });
        j = ThreadIndex.X;
        k = n;
        int total = query.Sum();
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k + total;
    }

    // The threads run the loop body a different number of times, and every run adds the same
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void GridStrideContextKernel(int[] buffer, int n)
    {
        int k = n;
        Gpu.GridStrideLoop(ref k, n, static (ref int context, int i) => { context += 1; });
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The device function runs the delegate in a body whose branch varies only where that body is called
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void RunsInBranchOfBodyKernel(int[] buffer, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        k = n;
        RunInBranchOfBody(set, n);
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The outer context is an element, which the analysis does not follow; its value reaches k through the inner context
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ElementContextKernel(int[] own, int[] buffer, int n)
    {
        int k = n;
        Gpu.ForUnroll(ref own[ThreadIndex.X], 0, 1, (ref int cell, int i) =>
        {
            int read = cell;
            Gpu.ForUnroll(ref k, 0, 1, (ref int context, int j) => { context += read; });
        });
        if (k > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // The query calls the method group, whose result varies without any variant value at the call
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void MethodGroupSelectorKernel(int[] input, int[] buffer)
    {
        int k = input.AsStackEnumerable().Select(AddOwnIndex).Sum();
        if (k > 0) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = k;
    }

    // A write through a context bound to memory that the analysis cannot follow may reach v, whose address is taken
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static unsafe void PointerContextWriteKernel(int[] buffer, int n)
    {
        int v = n;
        int* p = &v;
        Gpu.ForUnroll(ref *p, 0, 1, static (ref int context, int i) => { context = ThreadIndex.X; });
        if (v > 4) // reported
        {
            Gpu.SyncThreads();
        }

        buffer[ThreadIndex.X] = v;
    }

    // The inner context names k through the outer one, and every thread adds the same
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void NestedContextKernel(int[] buffer, int n)
    {
        int k = n;
        Gpu.ForUnroll(ref k, 0, 1, static (ref int outer, int i) =>
        {
            Gpu.ForUnroll(ref outer, 0, 4, static (ref int inner, int j) => { inner += j; });
        });
        if (k > 4)
        {
            Gpu.SyncThreads(); // not reported
        }

        buffer[ThreadIndex.X] = k;
    }

    // Holds no delegate either, and can be read, which a compound assignment needs
    public partial struct ReadableRunner
    {
        public bool IsOpen;

        public Action Assigned
        {
            get => static () => { };
            set
            {
                if (IsOpen)
                {
                    value();
                }
            }
        }
    }

    [GpuDeviceFunction]
    private static int AddOwnIndex(int value) => value + ThreadIndex.X;

    [GpuDeviceFunction]
    public static void RunInBranchOfBody(Action body, int n)
    {
        int limit = n;
        Action run = () =>
        {
            if (limit > 3)
            {
                body();
            }
        };
        limit = ThreadIndex.X;
        run();
    }

    [GpuDeviceFunction]
    public static void AddIndices(ref int sum)
    {
        Gpu.ForUnroll(ref sum, 0, 4, static (ref int context, int i) => { context += i; });
    }

    [GpuDeviceFunction]
    public static void AddLanes(ref int sum)
    {
        Gpu.ForUnroll(ref sum, 0, 4, static (ref int context, int i) => { context += ThreadIndex.X; });
    }

    [GpuDeviceFunction]
    public static int Lane() => ThreadIndex.X;
}

public partial struct LaneCellsCase
{
    public int[] Data;

    public ref int Cell => ref Data[DelegateCallUniformityKernels.Lane()];
}
