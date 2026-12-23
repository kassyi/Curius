using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers.StackArrays;

// CURI0091 for a stack array that a delegate stores outside its scope: one function per way to reach the lambda or local
// function that stores its argument. The store is marked "// store" where it is reported
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static partial class StackArrayDelegateStoreKernels
{
    [GpuDeviceFunction]
    public static int CalledByName(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int InvokeMember(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        if (other[0] > 0) { int[] a = [1, 2]; keep.Invoke(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int CopiedTwice(int[] other)
    {
        int[] kept = other;
        Action<int[]> first = x => { kept = x; }; // store
        Action<int[]> second = first;
        var keep = second;
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int MethodGroup(int[] other)
    {
        int[] kept = other;
        void Store(int[] x) { kept = x; } // store
        Action<int[]> keep = Store;
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int InvokeMethodGroup(int[] other)
    {
        int[] kept = other;
        Action<int[]> first = x => { kept = x; }; // store
        Action<int[]> keep = first.Invoke;
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int CastLambda(int[] other)
    {
        int[] kept = other;
        var keep = (Action<int[]>)(x => { kept = x; }); // store
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int NewDelegate(int[] other)
    {
        int[] kept = other;
        var keep = new Action<int[]>(x => { kept = x; }); // store
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int PassedToLocalFunction(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        void Apply(Action<int[]> f, int[] x) { f(x); }
        if (other[0] > 0) { int[] a = [1, 2]; Apply(x: a, f: keep); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int ReturnedByLocalFunction(int[] other)
    {
        int[] kept = other;
        void Store(int[] x) { kept = x; } // store
        Action<int[]> Make() => Store;
        var keep = Make();
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int GenericLocalFunction(int[] other)
    {
        int[] kept = other;
        void Store<T>(T tag, int[] x) { kept = x; } // store
        if (other[0] > 0) { int[] a = [1, 2]; Store(1, a); }
        return kept[0];
    }

    // Not reported: the function only reads its argument
    [GpuDeviceFunction]
    public static int CopyThatReads(int[] other)
    {
        int sum = 0;
        Action<int[]> first = x => { sum += x[0]; };
        Action<int[]> read = first;
        if (other[0] > 0) { int[] a = [1, 2]; read.Invoke(a); }
        return sum;
    }

    // Not reported: the array lives as long as the variable that keeps it
    [GpuDeviceFunction]
    public static int CopyThatStoresInTheSameScope(int[] other)
    {
        int[] kept = other;
        int[] a = [1, 2];
        Action<int[]> first = x => { kept = x; };
        Action<int[]> keep = first;
        keep(a);
        return kept[0];
    }

    // Not reported: the function that stores is called with another array, inside one that gets the stack array
    [GpuDeviceFunction]
    public static int StoreOfAnotherArrayInside(int[] other)
    {
        int[] kept = other;
        int sum = 0;
        Action<int[]> keep = x => { kept = x; };
        Action<int[]> first = x => { keep(other); sum += x[0]; };
        Action<int[]> outer = first;
        if (other[0] > 0) { int[] a = [1, 2]; outer(a); }
        return kept[0] + sum;
    }

    // Not reported: Apply runs two functions, and the one that gets the stack array only reads it
    [GpuDeviceFunction]
    public static int StackArrayForTheReaderOnly(int[] other)
    {
        int[] kept = other;
        int sum = 0;
        Action<int[]> keep = x => { kept = x; };
        Action<int[]> read = x => { sum += x[0]; };
        void Apply(Action<int[]> f, int[] x) { f(x); }
        Apply(keep, other);
        if (other[0] > 0) { int[] a = [1, 2]; Apply(read, a); }
        return kept[0] + sum;
    }

    // Not reported: the deconstruction replaces the function that stores, by one that is not followed
    [GpuDeviceFunction]
    public static int ReplacedFromTupleVariable(int[] other)
    {
        int[] kept = other;
        int sum = 0;
        Action<int[]> keep = x => { kept = x; };
        Action<int[]> read = x => { sum += x[0]; };
        keep(other);
        var pair = (read, 1);
        (keep, sum) = pair;
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0] + sum;
    }
}
