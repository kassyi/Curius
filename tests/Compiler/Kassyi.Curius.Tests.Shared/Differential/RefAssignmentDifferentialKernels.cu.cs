#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A struct whose getter, indexer and method write it. It is in the file of its kernels because a snapshot compiles one
/// file, and an indexer of a struct of another assembly is not supported.
/// </summary>
public partial struct RefAssignmentCounter
{
    public int X;

    public int Counted
    {
        get
        {
            X += 1;
            return X;
        }
    }

    public int this[int step]
    {
        get
        {
            X += step;
            return X;
        }
    }

    [GpuDeviceFunction]
    public int Add(int step)
    {
        X += step;
        return X;
    }
}

/// <summary>
/// Kernels that use a ref assignment <c>(r = ref p)</c> as an expression: in C# it is the variable <c>p</c> that
/// <c>r</c> now binds, in every position a variable can stand in. Each device function returns
/// <c>read * 100 + variable</c> for the thread index <c>t</c>, with <c>p</c> at <c>t</c> and the variable that
/// <c>r</c> bound before at 1000.
/// </summary>
public static partial class RefAssignmentDifferentialKernels
{
    [GpuDeviceFunction]
    private static int Bump(this ref RefAssignmentCounter counter)
    {
        counter.X += 5;
        return counter.X;
    }

    [GpuDeviceFunction]
    private static int Read(in RefAssignmentCounter counter) => counter.X;

    // A getter that writes its receiver writes p
    [GpuDeviceFunction]
    public static int Getter(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        int a = (r = ref p).Counted;
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void GetterKernel(int[] result) => result[ThreadIndex.X] = Getter(ThreadIndex.X);

    // So does an indexer
    [GpuDeviceFunction]
    public static int Indexer(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        int a = (r = ref p)[3];
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void IndexerKernel(int[] result) => result[ThreadIndex.X] = Indexer(ThreadIndex.X);

    // A method receives p itself
    [GpuDeviceFunction]
    public static int Method(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        int a = (r = ref p).Add(7);
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void MethodKernel(int[] result) => result[ThreadIndex.X] = Method(ThreadIndex.X);

    // So does an extension that takes its receiver by ref
    [GpuDeviceFunction]
    public static int RefExtension(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        int a = (r = ref p).Bump();
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void RefExtensionKernel(int[] result) => result[ThreadIndex.X] = RefExtension(ThreadIndex.X);

    // A ref argument is p
    [GpuDeviceFunction]
    public static int RefArgument(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        int a = Bump(ref (r = ref p));
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void RefArgumentKernel(int[] result) => result[ThreadIndex.X] = RefArgument(ThreadIndex.X);

    // An in argument reads p
    [GpuDeviceFunction]
    public static int InArgument(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        int a = Read(in (r = ref p));
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void InArgumentKernel(int[] result) => result[ThreadIndex.X] = InArgument(ThreadIndex.X);

    // A ref local initialized with the assignment binds p
    [GpuDeviceFunction]
    public static int RefLocal(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        ref var s = ref (r = ref p);
        int a = s.Counted;
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void RefLocalKernel(int[] result) => result[ThreadIndex.X] = RefLocal(ThreadIndex.X);

    // An assignment to it writes p
    [GpuDeviceFunction]
    public static int Target(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        (r = ref p) = new RefAssignmentCounter { X = t + 2 };
        int a = r.X;
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void TargetKernel(int[] result) => result[ThreadIndex.X] = Target(ThreadIndex.X);

    // A field of it is the field of p
    [GpuDeviceFunction]
    public static int Field(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        int a = (r = ref p).X += 4;
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void FieldKernel(int[] result) => result[ThreadIndex.X] = Field(ThreadIndex.X);

    // Read as a value, it is a copy of p
    [GpuDeviceFunction]
    public static int Value(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref var r = ref q;
        RefAssignmentCounter v = (r = ref p);
        int a = v.Counted;
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void ValueKernel(int[] result) => result[ThreadIndex.X] = Value(ThreadIndex.X);

    // A ref readonly local names p as readonly, so the getter writes a copy
    [GpuDeviceFunction]
    public static int ReadonlyGetter(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref readonly var r = ref q;
        int a = (r = ref p).Counted;
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void ReadonlyGetterKernel(int[] result) => result[ThreadIndex.X] = ReadonlyGetter(ThreadIndex.X);

    // So does a method
    [GpuDeviceFunction]
    public static int ReadonlyMethod(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 1000 };
        ref readonly var r = ref q;
        int a = (r = ref p).Add(7);
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void ReadonlyMethodKernel(int[] result) => result[ThreadIndex.X] = ReadonlyMethod(ThreadIndex.X);
}
