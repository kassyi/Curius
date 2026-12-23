#nullable enable
using System;
using System.Runtime.CompilerServices;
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

    public int Plain
    {
        get { return X; }
        set { X = value; }
    }

    [GpuDeviceFunction]
    public int Add(int step)
    {
        X += step;
        return X;
    }
}

/// <summary>An inline array that a ref local selects.</summary>
[InlineArray(4)]
public struct RefAssignmentBuffer
{
    private int _element;
}

/// <summary>
/// Kernels that use a ref assignment <c>(r = ref p)</c> as an expression: in C# it is the variable <c>p</c> that
/// <c>r</c> now binds, in every position a variable can stand in. Each device function returns
/// <c>read * 100 + variable</c> for the thread index <c>t</c>, with <c>p</c> at <c>t</c> and the variable that
/// <c>r</c> bound before at 1000. The functions named <c>Order...</c> use <c>r</c> first and bind it to <c>p</c> later in
/// the same expression: C# finds the variable that the first use names before it runs the later operand, so that use is
/// still <c>q</c>. They return <see cref="Pack"/> of the value read, <c>q</c> (at 40 before) and <c>p</c>.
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

    // As an operand it is the value of the element it binds
    [GpuKernel]
    public static void OperandKernel(int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> log = stackalloc int[2];
        log[1] = t + 5;
        ref int r = ref log[0];
        result[t] = (r = ref log[1]) + 1;
    }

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

    [GpuDeviceFunction]
    private static int Pack(int read, int q, int p) => read * 1000000 + q * 1000 + p;

    [GpuDeviceFunction]
    private static int AddTo(ref int target, int step)
    {
        target += step;
        return target;
    }

    [GpuDeviceFunction]
    private static int AddToCounter(ref RefAssignmentCounter counter, int step)
    {
        counter.X += step;
        return counter.X;
    }

    [GpuDeviceFunction]
    private static int Combine(in RefAssignmentCounter counter, int step) => counter.X * 3 + step;

    [GpuDeviceFunction]
    private static int BumpBy(this ref RefAssignmentCounter counter, int step)
    {
        counter.X += step;
        return counter.X;
    }

    // The target of an assignment is found before its value: q.X is written
    [GpuDeviceFunction]
    public static int OrderFieldTarget(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        r.X = (r = ref p).X + 1;
        return Pack(0, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderFieldTargetKernel(int[] result) => result[ThreadIndex.X] = OrderFieldTarget(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderWholeTarget(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        r = (r = ref p);
        q.X += 3;
        return Pack(0, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderWholeTargetKernel(int[] result) => result[ThreadIndex.X] = OrderWholeTarget(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderIntTarget(int t)
    {
        int p = t;
        int q = 40;
        ref int r = ref q;
        r = (r = ref p) + 1;
        return Pack(0, q, p);
    }

    [GpuKernel]
    public static void OrderIntTargetKernel(int[] result) => result[ThreadIndex.X] = OrderIntTarget(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderCompoundTarget(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        r.X += (r = ref p).X + 1;
        return Pack(0, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderCompoundTargetKernel(int[] result) => result[ThreadIndex.X] = OrderCompoundTarget(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderCoalesceTarget(int t)
    {
        int? p = t;
        int? q = null;
        ref int? r = ref q;
        r ??= (r = ref p);
        return Pack(0, q ?? 9, p ?? 9);
    }

    [GpuKernel]
    public static void OrderCoalesceTargetKernel(int[] result) => result[ThreadIndex.X] = OrderCoalesceTarget(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderDeconstruction(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        int a;
        (r.X, a) = ((r = ref p).X + 1, 2);
        return Pack(a, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderDeconstructionKernel(int[] result) => result[ThreadIndex.X] = OrderDeconstruction(ThreadIndex.X);

    // So is the receiver of a setter
    [GpuDeviceFunction]
    public static int OrderSetterTarget(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        r.Plain = (r = ref p).X + 1;
        return Pack(0, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderSetterTargetKernel(int[] result) => result[ThreadIndex.X] = OrderSetterTarget(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderSetterCompound(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        r.Plain += (r = ref p).X + 1;
        return Pack(0, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderSetterCompoundKernel(int[] result) => result[ThreadIndex.X] = OrderSetterCompound(ThreadIndex.X);

    // An argument passed by reference is bound before the arguments after it
    [GpuDeviceFunction]
    public static int OrderRefFieldArgument(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        int a = AddTo(ref r.X, (r = ref p).X);
        return Pack(a, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderRefFieldArgumentKernel(int[] result) => result[ThreadIndex.X] = OrderRefFieldArgument(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderRefArgument(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        int a = AddToCounter(ref r, (r = ref p).X);
        return Pack(a, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderRefArgumentKernel(int[] result) => result[ThreadIndex.X] = OrderRefArgument(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderInArgument(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        int a = Combine(in r, (r = ref p).X);
        return Pack(a, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderInArgumentKernel(int[] result) => result[ThreadIndex.X] = OrderInArgument(ThreadIndex.X);

    // The receiver of a call is found before its arguments
    [GpuDeviceFunction]
    public static int OrderReceiver(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        int a = r.Add((r = ref p).X);
        return Pack(a, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderReceiverKernel(int[] result) => result[ThreadIndex.X] = OrderReceiver(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderExtensionReceiver(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        int a = r.BumpBy((r = ref p).X);
        return Pack(a, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderExtensionReceiverKernel(int[] result) => result[ThreadIndex.X] = OrderExtensionReceiver(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderIndexerReceiver(int t)
    {
        var p = new RefAssignmentCounter { X = t };
        var q = new RefAssignmentCounter { X = 40 };
        ref var r = ref q;
        int a = r[(r = ref p).X];
        return Pack(a, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderIndexerReceiverKernel(int[] result) => result[ThreadIndex.X] = OrderIndexerReceiver(ThreadIndex.X);

    // So is the inline array of an element
    [GpuDeviceFunction]
    public static int OrderInlineArrayTarget(int t)
    {
        var p = new RefAssignmentBuffer();
        var q = new RefAssignmentBuffer();
        p[0] = t % 3 + 1;
        q[0] = 5;
        ref var r = ref q;
        r[(r = ref p)[0]] = 7;
        return Pack(0, q[t % 3 + 1], p[t % 3 + 1]);
    }

    [GpuKernel]
    public static void OrderInlineArrayTargetKernel(int[] result) => result[ThreadIndex.X] = OrderInlineArrayTarget(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderInlineArrayRead(int t)
    {
        var p = new RefAssignmentBuffer();
        var q = new RefAssignmentBuffer();
        p[0] = t % 3 + 1;
        q[0] = 5;
        ref var r = ref q;
        q[1] = 11;
        q[2] = 12;
        q[3] = 13;
        int a = r[(r = ref p)[0]];
        return Pack(a, r[0], p[0]);
    }

    [GpuKernel]
    public static void OrderInlineArrayReadKernel(int[] result) => result[ThreadIndex.X] = OrderInlineArrayRead(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderSpanTarget(int t)
    {
        int[] first = new int[4];
        int[] second = new int[4];
        Span<int> p = first;
        Span<int> q = second;
        p[0] = t % 3 + 1;
        q[t % 3 + 1] = 5;
        ref var r = ref q;
        r[(r = ref p)[0]] = 7;
        return Pack(0, q[t % 3 + 1], p[t % 3 + 1]);
    }

    [GpuKernel]
    public static void OrderSpanTargetKernel(int[] result) => result[ThreadIndex.X] = OrderSpanTarget(ThreadIndex.X);

    [GpuDeviceFunction]
    public static int OrderSpanRead(int t)
    {
        int[] first = new int[4];
        int[] second = new int[4];
        Span<int> p = first;
        Span<int> q = second;
        p[0] = t % 3 + 1;
        q[0] = 5;
        ref var r = ref q;
        q[1] = 11;
        q[2] = 12;
        q[3] = 13;
        int a = r[(r = ref p)[0]];
        return Pack(a, r[0], p[0]);
    }

    [GpuKernel]
    public static void OrderSpanReadKernel(int[] result) => result[ThreadIndex.X] = OrderSpanRead(ThreadIndex.X);

    [GpuDeviceFunction]
    private static RefAssignmentBuffer Copy(in RefAssignmentBuffer buffer) => buffer;

    // The element of a copy is read from the copy
    [GpuDeviceFunction]
    public static int OrderInlineArrayCopy(int t)
    {
        var p = new RefAssignmentBuffer();
        var q = new RefAssignmentBuffer();
        p[0] = t % 3 + 1;
        q[1] = 11;
        q[2] = 12;
        q[3] = 13;
        ref var r = ref q;
        int a = Copy(in r)[(r = ref p)[0]];
        return Pack(a, q[1], p[0]);
    }

    [GpuKernel]
    public static void OrderInlineArrayCopyKernel(int[] result) => result[ThreadIndex.X] = OrderInlineArrayCopy(ThreadIndex.X);

    // A barrier splits the kernel, so the access is a node of the lowered tree
    [GpuKernel]
    public static void OrderInlineArrayAfterBarrierKernel(int[] result)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        var p = new RefAssignmentBuffer();
        var q = new RefAssignmentBuffer();
        p[0] = t % 3 + 1;
        q[1] = 11;
        q[2] = 12;
        q[3] = 13;
        ref var r = ref q;
        int a = r[(r = ref p)[0]];
        result[t] = Pack(a, q[1], r[0]);
    }

    // The value of a pointer is read before the index, which binds r to p and moves q
    [GpuDeviceFunction]
    public static unsafe int OrderPointerRead(int t)
    {
        int* p = stackalloc int[1];
        int* q = stackalloc int[5];
        p[0] = t % 3 + 1;
        q[1] = 11;
        q[2] = 12;
        q[3] = 13;
        q[4] = 14;
        int* start = q;
        ref int* r = ref q;
        int a = r[(r = ref p)[0] - 1 + (int)(++q - start)];
        return Pack(a, (int)(q - start), r[0]);
    }

    [GpuKernel]
    public static void OrderPointerReadKernel(int[] result) => result[ThreadIndex.X] = OrderPointerRead(ThreadIndex.X);

    [GpuDeviceFunction]
    private static int Load(ref RefAssignmentIndexed indexed) => indexed.X;

    // The value of a store through an indexer binds r to p: the setter is called on q
    [GpuDeviceFunction]
    public static int OrderIndexerTargetValue(int t)
    {
        var p = new RefAssignmentIndexed { X = t };
        var q = new RefAssignmentIndexed { X = 40 };
        ref var r = ref q;
        r[0] = Load(ref (r = ref p)) + 5;
        return Pack(0, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderIndexerTargetValueKernel(int[] result) => result[ThreadIndex.X] = OrderIndexerTargetValue(ThreadIndex.X);

    // So does its index
    [GpuDeviceFunction]
    public static int OrderIndexerTargetIndex(int t)
    {
        var p = new RefAssignmentIndexed { X = t };
        var q = new RefAssignmentIndexed { X = 40 };
        ref var r = ref q;
        r[Load(ref (r = ref p))] = 5;
        return Pack(0, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderIndexerTargetIndexKernel(int[] result) => result[ThreadIndex.X] = OrderIndexerTargetIndex(ThreadIndex.X);

    // The value reads a field of p
    [GpuDeviceFunction]
    public static int OrderIndexerTargetField(int t)
    {
        var p = new RefAssignmentIndexed { X = t };
        var q = new RefAssignmentIndexed { X = 40 };
        ref var r = ref q;
        r[1] = (r = ref p).X + 5;
        return Pack(0, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderIndexerTargetFieldKernel(int[] result) => result[ThreadIndex.X] = OrderIndexerTargetField(ThreadIndex.X);

    // The index reads q before the value binds r to p
    [GpuDeviceFunction]
    public static int OrderIndexerTargetIndexRead(int t)
    {
        var p = new RefAssignmentIndexed { X = t };
        var q = new RefAssignmentIndexed { X = 40 };
        var z = new RefAssignmentIndexed();
        ref var r = ref q;
        z[r.X] = Load(ref (r = ref p)) + 5;
        return Pack(z.X, q.X, p.X);
    }

    [GpuKernel]
    public static void OrderIndexerTargetIndexReadKernel(int[] result) => result[ThreadIndex.X] = OrderIndexerTargetIndexRead(ThreadIndex.X);
}

/// <summary>A struct whose indexer stores the value and ten times the index.</summary>
public partial struct RefAssignmentIndexed
{
    public int X;

    public int this[int index]
    {
        get => X + index;
        set => X = value + index * 10;
    }
}
