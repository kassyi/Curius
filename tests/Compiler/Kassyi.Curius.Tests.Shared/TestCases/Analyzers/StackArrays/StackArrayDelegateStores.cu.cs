using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers.StackArrays;

/// <summary>A delegate type whose parameter names a lambda can use the other way round.</summary>
public delegate void CrossedNames(int[] x, int[] y);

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

    // The argument name is that of the delegate type (obj of Action<T>), not that of the lambda
    [GpuDeviceFunction]
    public static int NamedByTheDelegateType(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        if (other[0] > 0) { int[] a = [1, 2]; keep.Invoke(obj: a); }
        return kept[0];
    }

    // The y of the delegate type is the x of the lambda, which is stored
    [GpuDeviceFunction]
    public static int CrossedNamesThatStore(int[] other)
    {
        int[] kept = other;
        int sum = 0;
        CrossedNames keep = (y, x) => { kept = x; sum += y[0]; }; // store
        if (other[0] > 0) { int[] a = [1, 2]; keep(y: a, x: other); }
        return kept[0] + sum;
    }

    // A reference to the variable does not replace the delegate
    [GpuDeviceFunction]
    public static int PassedByIn(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        void Look(in Action<int[]> f) { }
        Look(in keep);
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int PassedByRefReadOnly(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        void Look(ref readonly Action<int[]> f) { }
        Look(ref keep);
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int ReadThroughRefReadOnlyLocal(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        ref readonly var alias = ref keep;
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int ReadThroughRefLocal(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        ref var alias = ref keep;
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static int ReturnedByReference(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        ref Action<int[]> Get() => ref keep;
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    [GpuDeviceFunction]
    public static unsafe int AddressTaken(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        Action<int[]>* address = &keep;
        if (other[0] > 0) { int[] a = [1, 2]; keep(a); }
        return kept[0];
    }

    // The function that returns the delegate is itself a delegate, which the analysis learns after its call
    [GpuDeviceFunction]
    public static int ReturnedByDelegateArgument(int[] other)
    {
        int[] kept = other;
        Action<int[]> keep = x => { kept = x; }; // store
        void Use(Func<Action<int[]>> f, int[] x) { var g = f(); g(x); }
        if (other[0] > 0) { int[] a = [1, 2]; Use(() => keep, a); }
        return kept[0];
    }

    // The function hands its argument back, and the caller stores it
    [GpuDeviceFunction]
    public static int ReturnedArgumentStoredByTheCaller(int[] other)
    {
        int[] kept = other;
        Func<int[], int[]> pick = x => x;
        if (other[0] > 0)
        {
            int[] a = [1, 2];
            kept = pick.Invoke(a); // store
        }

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

    // Not reported: the array that a function gets as an argument outlives the call that returns it
    [GpuDeviceFunction]
    public static int ArgumentHandedBack(int[] other)
    {
        int sum = 0;
        Func<int[], int[]> pick = x => x;
        var copy = pick;
        int[] Second(int[] x, int[] y) { int[] z = y; return z; }
        int Use(Func<int[], int[]> f, int[] x) => f(x)[0];
        if (other[0] > 0)
        {
            int[] a = [1, 2];
            sum += pick(a)[0] + pick.Invoke(a)[0] + copy(a)[0] + Second(other, a)[0] + Use(x => x, a);
        }

        return sum;
    }

    // Not reported: Apply runs nothing in the call that passes the stack array
    [GpuDeviceFunction]
    public static int NullForTheStackArray(int[] other)
    {
        int[] kept = other;
        int sum = 0;
        Action<int[]> keep = x => { kept = x; };
        void Apply(Action<int[]> f, int[] x) { if (f != null) { f(x); } sum += x[0]; }
        Apply(keep, other);
        if (other[0] > 0) { int[] a = [1, 2]; Apply(null, a); }
        return kept[0] + sum;
    }

    [GpuDeviceFunction]
    public static int LeftOutForTheStackArray(int[] other)
    {
        int[] kept = other;
        int sum = 0;
        Action<int[]> keep = x => { kept = x; };
        void Apply(int[] x, Action<int[]> f = null) { if (f != null) { f(x); } sum += x[0]; }
        Apply(other, keep);
        if (other[0] > 0) { int[] a = [1, 2]; Apply(a); }
        return kept[0] + sum;
    }

    // Not reported: the x of the delegate type is the y of the lambda, which is only read
    [GpuDeviceFunction]
    public static int CrossedNamesThatRead(int[] other)
    {
        int[] kept = other;
        int sum = 0;
        CrossedNames keep = (y, x) => { kept = x; sum += y[0]; };
        if (other[0] > 0) { int[] a = [1, 2]; keep(x: a, y: other); keep.Invoke(x: a, y: other); }
        return kept[0] + sum;
    }

    // Not reported: Pass gives the storing function to Skip only. Read and Skip return their function later than the
    // other arguments are seen, so the analysis first takes run(keep) for the only call
    [GpuDeviceFunction]
    public static int OtherPairOfFunctions(int[] other)
    {
        int[] kept = other;
        int sum = 0;
        Action<int[]> keep = x => { kept = x; };
        Action<int[]> read = x => { sum += x[0]; };
        Action<Action<int[]>> run = q => { int[] a = [1, 2]; q(a); };
        Action<Action<int[]>> skip = q => { q(other); };
        Action<int[]> Read() => read;
        Action<Action<int[]>> Skip() => skip;
        void Pass(Action<Action<int[]>> f, Action<int[]> p) { f(p); }
        Pass(run, Read());
        Pass(Skip(), keep);
        return kept[0] + sum;
    }

    [GpuDeviceFunction]
    private static void RunWith(Action<Action<int[]>> run, Action<int[]> f) => run(f);

    // Not reported: only the device function knows what it passes as f
    [GpuDeviceFunction]
    public static int CalledByAnotherMethod(int[] other)
    {
        int[] kept = other;
        int sum = 0;
        Action<int[]> keep = x => { kept = x; };
        void Run(Action<int[]> f)
        {
            var chosen = f ?? keep;
            if (other[0] > 0) { int[] a = [1, 2]; chosen(a); }
        }

        RunWith(Run, x => { sum += x[0]; });
        return kept[0] + sum;
    }
}
