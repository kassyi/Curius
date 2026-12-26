// ReSharper disable All
using System;
using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels where a call through a delegate decides whether the local <c>k</c>, or what a predicate returns, is the same
/// in every thread. Each sums the elements above <c>k</c> with <c>AsParallel()</c>, which the block may share only when
/// it is.
/// </summary>
public static partial class DelegateCallUniformityDifferentialKernels
{
    /// <summary>The number of threads of one block.</summary>
    public const int BlockSize = 32;

    // Calls an action it is given
    [GpuDeviceFunction]
    public static void Run(Action action)
    {
        action();
    }

    // Only the threads above 3 call it
    [GpuDeviceFunction]
    public static void RunAboveThree(Action action)
    {
        if (ThreadIndex.X > 3)
        {
            action();
        }
    }

    // Calls it from a lambda of its own, whose branch is on a value assigned after the lambda is created
    [GpuDeviceFunction]
    public static void RunWrapped(Action action, int value)
    {
        int limit = 0;
        Action wrapped = () =>
        {
            if (limit > 3)
            {
                action();
            }
        };
        limit = value;
        wrapped();
    }

    /// <summary>Calls an action only when it is open.</summary>
    public partial struct Gate
    {
        /// <summary>Whether the action is called.</summary>
        public bool IsOpen;

        /// <summary>Calls <paramref name="action"/> when the gate is open.</summary>
        [GpuDeviceFunction]
        public void Run(Action action)
        {
            if (IsOpen)
            {
                action();
            }
        }
    }

    [GpuDeviceFunction]
    public static bool IsAboveOwnIndex(int x) => x > ThreadIndex.X;

    // The assignment between the lambda and its call makes k uniform again; the call makes it thread-variant
    [GpuKernel]
    public static void CalledAfterUniformWriteKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        k = n;
        set();
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void CalledThroughCopyKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        Action copy = set;
        k = n;
        copy();
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void LambdaCallsLocalFunctionKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        void Set() => k = ThreadIndex.X;
        Action set = () => Set();
        k = n;
        set();
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void LocalFunctionMethodGroupKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        void Set() => k = ThreadIndex.X;
        Action set = Set;
        k = n;
        set();
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void CalledInLoopKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        for (int i = 0; i < n; i++)
        {
            k = n;
            set();
        }

        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuKernel]
    public static void PassedToDeviceFunctionKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        k = n;
        Run(set);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The body copies j, which is thread-variant only where the delegate is called
    [GpuKernel]
    public static void ReadsVariantValueAtCallKernel(int[] s, int[] o, int n)
    {
        int j = n;
        int k = n;
        Action copy = () => k = j;
        j = ThreadIndex.X;
        copy();
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // One delegate calls another
    [GpuKernel]
    public static void DelegateCallsDelegateKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action inner = () => k = ThreadIndex.X;
        Action outer = () => inner();
        k = n;
        outer();
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // Only the threads above 3 call it, and it writes a value that is the same in every thread
    [GpuKernel]
    public static void CalledInBranchKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        k = n;
        if (ThreadIndex.X > 3)
        {
            set();
        }

        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The branch around the call is in the device function
    [GpuKernel]
    public static void CalledByPartOfBlockKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        k = n;
        RunAboveThree(set);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The threads run the body a different number of times: once below 4, never above
    [GpuKernel]
    public static void CalledPerIterationKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Gpu.GridStrideLoop(n, i => { k += 1; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The body writes the context it is given by reference: eight threads run it, the others leave the context alone
    [GpuKernel]
    public static void ContextPerIterationKernel(int[] s, int[] o, int n)
    {
        int k = n;
        Gpu.GridStrideLoop(ref k, 2 * n, static (ref int context, int i) => { context = 5; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The second call of the local function runs the delegate after the uniform assignment
    [GpuKernel]
    public static void LocalFunctionCalledTwiceKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        void CallSet() => set();
        CallSet();
        k = n;
        CallSet();
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The branch is inside the body, on a value that is thread-variant only at the call
    [GpuKernel]
    public static void BranchInBodyKernel(int[] s, int[] o, int n)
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
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The predicate reads k where it runs, after k became thread-variant
    [GpuKernel]
    public static void PredicateReadsLaterWriteKernel(int[] s, int[] o, int n)
    {
        int k = n;
        Func<int, bool> above = x => x > k;
        k = ThreadIndex.X;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(above).AsParallel().Sum();
    }

    // A method group as the predicate: of a local function that reads k, and of a device function that reads the index
    [GpuKernel]
    public static void LocalFunctionPredicateKernel(int[] s, int[] o, int n)
    {
        int k = n;
        bool IsAbove(int x) => x > k;
        k = ThreadIndex.X;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(IsAbove).AsParallel().Sum();
    }

    [GpuKernel]
    public static void DeviceFunctionPredicateKernel(int[] s, int[] o, int n)
    {
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(IsAboveOwnIndex).AsParallel().Sum() + n - n;
    }

    // The field of the receiver decides which threads call it
    [GpuKernel]
    public static void ReceiverDecidesKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        var gate = new Gate { IsOpen = ThreadIndex.X > 3 };
        k = n;
        gate.Run(set);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The branch is in a lambda of the device function
    [GpuKernel]
    public static void WrappedInDeviceFunctionKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = 5;
        k = n;
        RunWrapped(set, ThreadIndex.X);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // Any stops at the first element that is not below j, so the threads call the predicate a different number of times
    [GpuKernel]
    public static void PredicateCallCountKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int j = n;
        Func<int, bool> reaches = x =>
        {
            k += 1;
            return x >= j;
        };
        j = ThreadIndex.X;
        bool found = s.AsStackEnumerable().Any(reaches);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum() + (found ? 0 : 1);
    }

    // The filter passes a different number of elements to the selector in each thread
    [GpuKernel]
    public static void SelectorCallCountKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int j = n;
        var query = s.AsStackEnumerable().Where(x => x > j).Select(x =>
        {
            k += 1;
            return x;
        });
        j = ThreadIndex.X;
        int total = query.Sum();
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum() + (total < 0 ? 1 : 0);
    }

    // The uniform assignment comes after the call: every thread sums the same elements
    [GpuKernel]
    public static void UniformWriteAfterCallKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        Action set = () => k = ThreadIndex.X;
        set();
        k = n;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The body of the unrolled loop names k by its context parameter
    [GpuKernel]
    public static void UnrolledContextKernel(int[] s, int[] o, int n)
    {
        int k = n - n;
        Gpu.ForUnroll(ref k, 0, 4, static (ref int context, int i) => { context += ThreadIndex.X; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The same through the context of an inner loop
    [GpuKernel]
    public static void NestedUnrolledContextKernel(int[] s, int[] o, int n)
    {
        int k = n - n;
        Gpu.ForUnroll(ref k, 0, 2, static (ref int outer, int i) =>
        {
            Gpu.ForUnroll(ref outer, 0, 2, static (ref int inner, int j) => { inner += ThreadIndex.X; });
        });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // Every thread adds the same: 0 + 1 + 2 + 3
    [GpuKernel]
    public static void UniformUnrolledContextKernel(int[] s, int[] o, int n)
    {
        int k = n;
        Gpu.ForUnroll(ref k, 0, 4, static (ref int context, int i) => { context += i; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The context is a ref local, another name for k
    [GpuKernel]
    public static void RefLocalContextKernel(int[] s, int[] o, int n)
    {
        int k = n - n;
        ref int r = ref k;
        Gpu.ForUnroll(ref r, 0, 4, static (ref int context, int i) => { context += ThreadIndex.X; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // Each thread passes another variable
    [GpuKernel]
    public static void ConditionalContextKernel(int[] s, int[] o, int n)
    {
        int low = n;
        int high = n + 1;
        int k = 0;
        Gpu.ForUnroll(ref (ThreadIndex.X > 3 ? ref high : ref low), 0, 1, (ref int context, int i) => { k = context; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The getter returns another element to each thread
    [GpuKernel]
    public static void GetterContextKernel(int[] s, int[] own, int[] o, int n)
    {
        int k = 0;
        var cells = new LaneCells { Data = own };
        Gpu.ForUnroll(ref cells.Cell, 0, 1, (ref int context, int i) => { k = context; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The context is the ref parameter of a local function, and v is written under its own name
    [GpuKernel]
    public static void ReferenceParameterContextKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int v = n - n;
        Read(ref v);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();

        void Read(ref int q)
        {
            v = 4 * ThreadIndex.X;
            Gpu.ForUnroll(ref q, 0, 1, (ref int context, int i) => { k = context; });
        }
    }

    // The context is v, which is written through the ref parameter of a local function
    [GpuKernel]
    public static void VariableContextKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int v = n - n;
        Read(ref v);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();

        void Read(ref int q)
        {
            q = 4 * ThreadIndex.X;
            Gpu.ForUnroll(ref v, 0, 1, (ref int context, int i) => { k = context; });
        }
    }

    // The recursive call of a local function writes the captured variable
    [GpuKernel]
    public static void RecursiveWriteKernel(int[] s, int[] o, int n)
    {
        int m = n - n;
        Store(0, 1);
        int k = m;
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();

        void Store(int value, int depth)
        {
            m = value;
            if (depth > 0)
            {
                Store(4 * ThreadIndex.X, depth - 1);
            }
        }
    }

    // The same, read through the context of a loop
    [GpuKernel]
    public static void RecursiveWriteContextKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int m = n - n;
        Store(0, 1);
        Gpu.ForUnroll(ref m, 0, 1, (ref int context, int i) => { k = context; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();

        void Store(int value, int depth)
        {
            m = value;
            if (depth > 0)
            {
                Store(4 * ThreadIndex.X, depth - 1);
            }
        }
    }

    // Both values are read before the first variable is written
    [GpuKernel]
    public static void SwapKernel(int[] s, int[] o, int n)
    {
        int a = 4 * ThreadIndex.X;
        int k = n - n;
        (a, k) = (k, a);
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The same, read through the context of a loop
    [GpuKernel]
    public static void SwapContextKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int a = 4 * ThreadIndex.X;
        int b = n - n;
        (a, b) = (b, a);
        Gpu.ForUnroll(ref b, 0, 1, (ref int context, int i) => { k = context; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    // The analysis takes v as uniform here, as the later argument replaces its value; the context still differs
    [GpuKernel]
    public static void LaterArgumentContextKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int m = 4 * ThreadIndex.X;
        int v = First(m, m = 0);
        Gpu.ForUnroll(ref v, 0, 1, (ref int context, int i) => { k = context; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();

        static int First(int first, int second) => first;
    }

    // The same for a value read through a pointer
    [GpuKernel]
    public static unsafe void PointerReadContextKernel(int[] s, int[] o, int n)
    {
        int k = 0;
        int own = n - n;
        int* p = &own;
        own = 4 * ThreadIndex.X;
        int v = *p;
        Gpu.ForUnroll(ref v, 0, 1, (ref int context, int i) => { k = context; });
        o[ThreadIndex.X] = s.AsStackEnumerable().Where(x => x > k).AsParallel().Sum();
    }

    [GpuDeviceFunction]
    public static int Lane() => ThreadIndex.X;
}

/// <summary>A getter that returns the element of the calling thread.</summary>
public partial struct LaneCells
{
    public int[] Data;

    public ref int Cell => ref Data[DelegateCallUniformityDifferentialKernels.Lane()];
}
