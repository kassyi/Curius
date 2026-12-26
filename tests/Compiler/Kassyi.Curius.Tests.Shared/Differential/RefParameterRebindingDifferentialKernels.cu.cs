#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct that a by-reference parameter names.</summary>
public struct RefParameterPair
{
    public int X;
    public int Y;
}

/// <summary>
/// Device functions that bind a by-reference parameter to another variable (<c>x = ref y</c>): a use of the parameter
/// after it reads and writes the other variable, and the variable that the caller passed keeps its value. Each kernel
/// packs what the function returns and the caller's variables after the call.
/// </summary>
[SkipSnapshotConsistency("Verified by RefParameterRebindingDifferentialTests on the managed, native and CUDA paths")]
public static partial class RefParameterRebindingDifferentialKernels
{
    [GpuDeviceFunction]
    private static int Pack(int returned, int a, int b) => returned * 1000000 + a * 1000 + b;

    [GpuDeviceFunction]
    private static bool BindBool(ref bool x, ref bool y)
    {
        x = ref y;
        return x;
    }

    [GpuKernel]
    public static void BoolKernel(int[] result)
    {
        int t = ThreadIndex.X;
        bool a = false;
        bool b = t % 2 == 0;
        bool f = BindBool(ref a, ref b);
        result[t] = Pack(f ? 1 : 0, a ? 1 : 0, b ? 1 : 0);
    }

    [GpuDeviceFunction]
    private static int WriteAfter(ref int x, ref int y)
    {
        x = 5;
        x = ref y;
        x += 7;
        return x;
    }

    [GpuKernel]
    public static void WriteKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int b = t;
        int f = WriteAfter(ref a, ref b);
        result[t] = Pack(f, a, b);
    }

    // The target in parentheses, of a parameter and of a ref local
    [GpuDeviceFunction]
    private static int BindInParentheses(ref int x, ref int y)
    {
        ref int r = ref x;
        ((r)) = ref y;
        (x) = ref y;
        r += 1;
        x += 2;
        return x;
    }

    [GpuKernel]
    public static void ParenthesesKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int b = t;
        int f = BindInParentheses(ref a, ref b);
        result[t] = Pack(f, a, b);
    }

    [GpuDeviceFunction]
    private static int BindStruct(ref RefParameterPair x, ref RefParameterPair y)
    {
        x = ref y;
        x.X = 9;
        return x.Y;
    }

    [GpuKernel]
    public static void StructKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = 1, Y = 2 };
        var b = new RefParameterPair { X = 3, Y = t };
        int f = BindStruct(ref a, ref b);
        result[t] = Pack(f, a.X, b.X);
    }

    [GpuDeviceFunction]
    private static int BindIn(in int x, in int y)
    {
        int before = x;
        x = ref y;
        return before * 100 + x;
    }

    [GpuKernel]
    public static void InKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 2;
        int b = t;
        int f = BindIn(in a, in b);
        result[t] = Pack(f, a, b);
    }

    [GpuDeviceFunction]
    private static int BindRefReadOnly(ref readonly int x, ref int y)
    {
        x = ref y;
        y = 6;
        return x;
    }

    [GpuKernel]
    public static void RefReadOnlyKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 2;
        int b = t;
        int f = BindRefReadOnly(ref a, ref b);
        result[t] = Pack(f, a, b);
    }

    [GpuDeviceFunction]
    private static int BindOut(out int x, ref int y)
    {
        x = 4;
        x = ref y;
        x = 8;
        return y;
    }

    [GpuKernel]
    public static void OutKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int b = t;
        int f = BindOut(out int a, ref b);
        result[t] = Pack(f, a, b);
    }

    // x names the two variables in turn
    [GpuDeviceFunction]
    private static int BindInLoop(ref int x, ref int y, int n)
    {
        ref int first = ref x;
        for (int i = 0; i < n; i++)
        {
            x += i + 1;
            x = ref (i % 2 == 0 ? ref y : ref first);
        }

        return x;
    }

    [GpuKernel]
    public static void LoopKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 10;
        int b = 20;
        int f = BindInLoop(ref a, ref b, t % 4);
        result[t] = Pack(f, a, b);
    }

    [GpuDeviceFunction]
    private static int BindAsOperand(ref int x, ref int y) => (x = ref y) + 1;

    [GpuKernel]
    public static void OperandKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int b = t;
        int f = BindAsOperand(ref a, ref b);
        result[t] = Pack(f, a, b);
    }

    [GpuDeviceFunction]
    private static void BindAsTarget(ref int x, ref int y) => (x = ref y) = 3;

    [GpuKernel]
    public static void TargetKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int b = t;
        BindAsTarget(ref a, ref b);
        result[t] = Pack(0, a, b);
    }

    // The value binds x to y: the store goes to the variable that x named first
    [GpuDeviceFunction]
    private static void BindInValue(ref RefParameterPair x, ref RefParameterPair y) => x.X = (x = ref y).X + 1;

    [GpuKernel]
    public static void ValueOrderKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = 100 };
        var b = new RefParameterPair { X = t };
        BindInValue(ref a, ref b);
        result[t] = Pack(0, a.X, b.X);
    }

    // The second target binds x to y: the 5 goes to the variable that x named first
    [GpuDeviceFunction]
    private static void BindInTarget(ref RefParameterPair x, ref RefParameterPair y)
    {
        (x.X, (x = ref y).X) = (5, 2);
    }

    [GpuKernel]
    public static void TargetOrderKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var a = new RefParameterPair { X = t };
        var b = new RefParameterPair { X = t };
        BindInTarget(ref a, ref b);
        result[t] = Pack(0, a.X, b.X);
    }

    // The callee of a callee writes through the parameter that was bound
    [GpuDeviceFunction]
    private static void AddOne(ref int value) => value++;

    [GpuDeviceFunction]
    private static int PassOn(ref int x, ref int y)
    {
        x = ref y;
        AddOne(ref x);
        return x;
    }

    [GpuKernel]
    public static void PassOnKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int b = t;
        int f = PassOn(ref a, ref b);
        result[t] = Pack(f, a, b);
    }

    [GpuDeviceFunction]
    private static int BindElement(ref int x, int[] values, int index)
    {
        x = ref values[index];
        x = index + 1;
        return x;
    }

    [GpuKernel]
    public static void ElementKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int f = BindElement(ref a, result, t);
        result[t] = Pack(f, a, result[t]);
    }

    // The element is read before the call and after it: the write through x reaches memory that no argument names
    [GpuKernel]
    public static void ElementOrderKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        result[t] = 5;
        int f = result[t] + BindElement(ref a, result, t) * 10 + result[t];
        result[t] = Pack(f, a, 0);
    }

    // The write through x after the call is evaluated in the C# order: y is written before it is read
    [GpuDeviceFunction]
    private static int Bump(ref int x, ref int y)
    {
        x = ref y;
        x++;
        return 1;
    }

    [GpuKernel]
    public static void OrderKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int b = t;
        int f = b + Bump(ref a, ref b) * 10 + b;
        result[t] = Pack(f, a, b);
    }

    [GpuKernel]
    public static void LocalFunctionKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int b = t;
        int f = Bind(ref a, ref b);
        result[t] = Pack(f, a, b);

        static int Bind(ref int x, ref int y)
        {
            x = ref y;
            x += 2;
            return x;
        }
    }

    // Parameters of a kernel that it takes as a value: x starts at that value
    [GpuKernel]
    public static void KernelInKernel(in int x, in int y, int[] result)
    {
        int t = ThreadIndex.X;
        int first = x;
        if (t % 2 == 0)
        {
            x = ref y;
        }

        result[t] = Pack(first, x, y);
    }

    [GpuKernel]
    public static void KernelRefReadOnlyKernel(ref readonly RefParameterPair x, in RefParameterPair y, int[] result)
    {
        int t = ThreadIndex.X;
        int first = x.X;
        int second = (x = ref y).Y;
        result[t] = Pack(first, second, x.X);
    }

    // x and result may share memory, so the kernel has a form that takes x by address
    [GpuKernel]
    public static void KernelElementKernel(in int x, int[] result)
    {
        int t = ThreadIndex.X;
        int first = x;
        result[t] = t + 1;
        x = ref result[t];
        result[t] += 5;
        result[t] = Pack(0, first, x);
    }

    [GpuKernel]
    public static void KernelArrayKernel(in int[] x, in int[] y, int[] result)
    {
        int t = ThreadIndex.X;
        int first = x[0];
        x = ref y;
        result[t] = Pack(0, first, x[0]);
    }

    [GpuKernel]
    public static void KernelRefArrayKernel(ref int[] x, ref int[] y, int[] result)
    {
        int t = ThreadIndex.X;
        int first = x[0];
        x = ref y;
        result[t] = Pack(0, first, x[0]);
    }

    // The kernel suspends: x starts at the value again in every state
    [GpuKernel]
    public static void KernelBarrierKernel(in int x, in int y, int[] result)
    {
        int t = ThreadIndex.X;
        int first = x;
        Gpu.SyncThreads();
        first += x;
        x = ref y;
        result[t] = Pack(first, x, 0);
    }

    // The parameter is bound before the barrier and again after it. No use after the barrier reads the first binding,
    // which the state machine does not keep (CURI0039; kept in StackLiftedLocalsDifferentialKernels)
    [GpuDeviceFunction]
    private static int BindOnBothSidesOfABarrier(ref int x, ref int y)
    {
        x = ref y;
        x += 2;
        Gpu.SyncThreads();
        x = ref y;
        x += 3;
        return x;
    }

    [GpuKernel]
    public static void BarrierKernel(int[] result)
    {
        int t = ThreadIndex.X;
        int a = 1;
        int b = t;
        int f = BindOnBothSidesOfABarrier(ref a, ref b);
        result[t] = Pack(f, a, b);
    }
}
