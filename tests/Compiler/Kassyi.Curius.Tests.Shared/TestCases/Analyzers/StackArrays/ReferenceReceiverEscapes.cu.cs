using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers.StackArrays;

public struct ReceiverHolder
{
    public int[] Items;
    public int First;
}

public static partial class ReferenceReceiverExtensions
{
    [GpuDeviceFunction]
    public static ref int Self(this ref int x) => ref x;

    [GpuDeviceFunction]
    public static ref readonly int SelfIn(this in int x) => ref x;

    [GpuDeviceFunction]
    public static ref readonly int Pass(in int x) => ref x;

    [GpuDeviceFunction]
    public static int Twice(this in int x) => x * 2;

    [GpuDeviceFunction]
    public static ReceiverHolder Wrap(this in int x, int[] items) => new ReceiverHolder { Items = items, First = x };

    extension(ref int x)
    {
        [GpuDeviceFunction]
        public ref int BlockSelf() => ref x;
    }
}

// A call that takes an element of a stack array by reference without a keyword, and may return that reference
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static partial class ReferenceReceiverEscapeKernels
{
    [GpuDeviceFunction]
    public static ref int RefReceiver()
    {
        int[] a = new int[4];
        return ref a[0].Self();
    }

    [GpuDeviceFunction]
    public static ref readonly int InReceiver()
    {
        int[] a = new int[4];
        return ref a[0].SelfIn();
    }

    [GpuDeviceFunction]
    public static ref readonly int InArgument()
    {
        int[] a = new int[4];
        return ref ReferenceReceiverExtensions.Pass(a[0]);
    }

    [GpuDeviceFunction]
    public static ref int BlockReceiver()
    {
        int[] a = new int[4];
        return ref a[0].BlockSelf();
    }

    // The array of the caller lives on, a value holds no address, and a struct of an array holds the array it is given
    [GpuDeviceFunction]
    public static ref int CallerArray(int[] a) => ref a[0].Self();

    [GpuDeviceFunction]
    public static int ValueOfReceiver()
    {
        int[] a = new int[4];
        return a[0].Self() + a[1].Twice();
    }

    [GpuDeviceFunction]
    public static ReceiverHolder HolderOfCallerArray(int[] items)
    {
        int[] a = new int[4];
        return a[0].Wrap(items);
    }

    [GpuKernel]
    public static void ReceiverKernel(int[] o)
    {
        o[0] = RefReceiver() + InReceiver() + InArgument() + BlockReceiver() + CallerArray(o) + ValueOfReceiver() +
               HolderOfCallerArray(o).First;
    }
}

public static partial class ReferenceReceiverExtensions
{
    [GpuDeviceFunction]
    public static ref int SelfThroughCall(this ref int x)
    {
        ref int r = ref x.Self();
        return ref r;
    }

    [GpuDeviceFunction]
    public static ref int SelfOnBothPaths(this ref int x)
    {
        if (x > 0)
        {
            return ref x;
        }

        return ref x.Self();
    }

    [GpuDeviceFunction]
    public static ref int SelfOrOther(this ref int x, int[] other)
    {
        if (x > 0)
        {
            return ref x;
        }

        return ref other[0];
    }

    [GpuDeviceFunction]
    public static ref int OtherThroughLocal(this ref int x, int[] other)
    {
        ref int r = ref other[x];
        return ref r;
    }

    [GpuDeviceFunction]
    public static ref int OtherThroughReplacedLocal(this ref int x, int[] other)
    {
        ref int r = ref x;
        r = ref other[x];
        return ref r;
    }

    [GpuDeviceFunction]
    public static ref int Repeat(this ref int x, int n) => ref (n > 0 ? ref x.Repeat(n - 1) : ref x);
}

// Certain through more than one step, and only possible
public static partial class ReferenceReceiverEscapeKernels
{
    [GpuDeviceFunction]
    public static ref int ThroughCallAndLocal()
    {
        int[] a = new int[4];
        ref int r = ref a[1].SelfThroughCall();
        return ref r;
    }

    [GpuDeviceFunction]
    public static ref int OnBothPaths()
    {
        int[] a = new int[4];
        return ref a[1].SelfOnBothPaths();
    }

    [GpuDeviceFunction]
    public static ref int OnePathOfCallee(int[] o)
    {
        int[] a = new int[4];
        return ref a[1].SelfOrOther(o);
    }

    [GpuDeviceFunction]
    public static ref int OnePathOfCaller(int[] o)
    {
        int[] a = new int[4];
        return ref (o[0] > 0 ? ref a[1].Self() : ref o[0]);
    }

    [GpuDeviceFunction]
    public static ref int ReplacedLocal(int[] o)
    {
        int[] a = new int[4];
        ref int r = ref a[1].Self();
        r = ref o[0];
        return ref r;
    }

    [GpuDeviceFunction]
    public static ref int LocalOfCallee(int[] o)
    {
        int[] a = new int[4];
        return ref a[1].OtherThroughLocal(o);
    }

    [GpuDeviceFunction]
    public static ref int ReplacedLocalOfCallee(int[] o)
    {
        int[] a = new int[4];
        return ref a[1].OtherThroughReplacedLocal(o);
    }

    [GpuDeviceFunction]
    public static ref int RecursiveCallee()
    {
        int[] a = new int[4];
        return ref a[1].Repeat(2);
    }
}

public static partial class ReferenceReceiverExtensions
{
    [GpuDeviceFunction]
    public static ref readonly int Second(in int x, in int y) => ref y;

    [GpuDeviceFunction]
    public static ref int SelfOnBothBranches(this ref int x) => ref (x > 0 ? ref x : ref x.Self());
}

// A conditional reference, and a callee that returns one of two references
public static partial class ReferenceReceiverEscapeKernels
{
    [GpuDeviceFunction]
    public static ref int BothBranches(int n)
    {
        int[] a = new int[4];
        return ref (n > 0 ? ref a[1].Self() : ref a[2].Self());
    }

    [GpuDeviceFunction]
    public static ref int BothBranchesOfCallee()
    {
        int[] a = new int[4];
        return ref a[1].SelfOnBothBranches();
    }

    [GpuDeviceFunction]
    public static ref readonly int ReturnedArgument(int[] o)
    {
        int[] a = new int[4];
        return ref ReferenceReceiverExtensions.Second(o[0], a[1]);
    }

    [GpuDeviceFunction]
    public static ref readonly int OtherArgument(int[] o)
    {
        int[] a = new int[4];
        return ref ReferenceReceiverExtensions.Second(a[1], o[0]);
    }

    [GpuDeviceFunction]
    public static ref readonly int NamedArguments(int[] o)
    {
        int[] a = new int[4];
        return ref ReferenceReceiverExtensions.Second(y: a[1], x: o[0]);
    }
}
