using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Opening;

public partial struct FormPair
{
    public int First;
    public int Second;

    public int Doubled
    {
        [GpuDeviceFunction] readonly get => First * 2;
        [GpuDeviceFunction] set => First = value / 2;
    }

    [GpuDeviceFunction]
    public readonly void Deconstruct(out int first, out int second)
    {
        first = First;
        second = Second;
    }
}

public partial struct FormNumber
{
    public int Value;

    [GpuDeviceFunction]
    public static implicit operator FormNumber(int value) => new() { Value = value };
}

public partial class FormObject
{
    public int First;
}

// One deconstructing assignment per method: the ones that are opened into plain statements
[SkipSnapshotConsistency("Read by the tests of the opening, which turn it on")]
public static partial class ListedDeconstructions
{
    [GpuDeviceFunction]
    public static int Suspend(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    public static (int, int) MakePair(int first, int second) => (first, second);

    [GpuDeviceFunction]
    public static void Locals(int p)
    {
        int x, y;
        (x, y) = (p, Suspend(p = 3));
    }

    [GpuDeviceFunction]
    public static void Parameters(int x, int y)
    {
        (x, y) = (y, x);
    }

    [GpuDeviceFunction]
    public static void Fields(FormPair pair)
    {
        (pair.First, pair.Second) = (pair.Second, pair.First);
    }

    [GpuDeviceFunction]
    public static void Elements(int[] a, int i)
    {
        (a[i], a[0]) = (i++, Suspend(i));
    }

    [GpuDeviceFunction]
    public static void NewVariables(int p)
    {
        var (x, y) = (p, p + 1);
    }

    [GpuDeviceFunction]
    public static void NewAndOldVariables(int p)
    {
        int x;
        (x, long y) = (p, p + 1);
    }

    [GpuDeviceFunction]
    public static void Discards(int p)
    {
        (_, _) = (1, Suspend(p));
    }

    [GpuDeviceFunction]
    public static void DiscardedConstants()
    {
        (_, _) = (1, 2);
    }

    [GpuDeviceFunction]
    public static void Conversions(int p)
    {
        byte x;
        double y;
        (x, y) = (1, p);
    }

    [GpuDeviceFunction]
    public static void TupleOfACall(int p)
    {
        long x;
        (x, var y) = MakePair(p, p);
    }

    [GpuDeviceFunction]
    public static void TupleOfAVariable((int, int) pair)
    {
        var (x, y) = pair;
    }

    [GpuDeviceFunction]
    public static void InsideABranch(int p)
    {
        if (p > 0)
        {
            var (x, y) = (p, p);
        }
    }
}

// The ones that keep the translation they have
[SkipSnapshotConsistency("Read by the tests of the opening, which turn it on")]
public static partial class OtherDeconstructions
{
    [GpuDeviceFunction]
    public static ref int Select(ref int value) => ref value;

    public static void HostMethod(int x, int y)
    {
        (x, y) = (y, x);
    }

    [GpuDeviceFunction]
    public static void ElementsOfTwoDimensions(int[,] a, int i)
    {
        (a[i, 1], i) = (i, 0);
    }

    [GpuDeviceFunction]
    public static void Generic<T>(int x, int y) where T : unmanaged
    {
        (x, y) = (y, x);
    }

    [GpuDeviceFunction]
    public static void ExpressionBody(int x, int y) => (x, y) = (y, x);

    [GpuDeviceFunction]
    public static void LocalFunction(int p)
    {
        void Swap(int x, int y)
        {
            (x, y) = (y, x);
        }

        Swap(p, p);
    }

    [GpuDeviceFunction]
    public static void ValueIsUsed(int x, int y)
    {
        var pair = (x, y) = (y, x);
    }

    [GpuDeviceFunction]
    public static void InTheHeadOfALoop(int x, int y)
    {
        for ((x, y) = (y, x); x < y; x++)
        {
        }
    }

    [GpuDeviceFunction]
    public static void WithoutBraces(int x, int y)
    {
        if (x > y)
            (x, y) = (y, x);
    }

    [GpuDeviceFunction]
    public static void Labeled(int x, int y)
    {
    start:
        (x, y) = (y, x);
        if (x > y)
        {
            goto start;
        }
    }

    [GpuDeviceFunction]
    public static void InASwitchSection(int x, int y)
    {
        switch (x)
        {
            case 1:
                (x, y) = (y, x);
                break;
        }
    }

    [GpuDeviceFunction]
    public static void NestedTargets(int p)
    {
        int x, y, z;
        (x, (y, z)) = (p, (p, p));
    }

    [GpuDeviceFunction]
    public static void ReferenceParameters(ref int x, ref int y)
    {
        (x, y) = (y, x);
    }

    [GpuDeviceFunction]
    public static void ReferenceLocal(int p)
    {
        ref int x = ref p;
        int y;
        (x, y) = (1, 2);
    }

    [GpuDeviceFunction]
    public static void PropertyTarget(FormPair pair)
    {
        int y;
        (pair.Doubled, y) = (4, 2);
    }

    [GpuDeviceFunction]
    public static void CallTarget(int p)
    {
        int y;
        (Select(ref p), y) = (1, 2);
    }

    [GpuDeviceFunction]
    public static void SpanElementTarget(System.Span<int> span)
    {
        (span[0], span[1]) = (span[1], span[0]);
    }

    [GpuDeviceFunction]
    public static unsafe void PointerTarget(int* p)
    {
        (*p, p[1]) = (p[1], *p);
    }

    [GpuDeviceFunction]
    public static void FromTheEnd(int[] a)
    {
        (a[^1], a[0]) = (1, 2);
    }

    [GpuDeviceFunction]
    public static void ParenthesizedArray(int[] a)
    {
        int y;
        ((a)[0], y) = (1, 2);
    }

    [GpuDeviceFunction]
    public static void ArrayValues(int[] a, int[] b)
    {
        (a, b) = (b, a);
    }

    [GpuDeviceFunction]
    public static void DeconstructMethod(FormPair pair)
    {
        var (x, y) = pair;
    }

    [GpuDeviceFunction]
    public static void ConditionalTuple(bool c, (int, int) p, (int, int) q)
    {
        var (x, y) = c ? p : q;
    }

    [GpuDeviceFunction]
    public static void UserConversion(int p)
    {
        FormNumber x;
        int y;
        (x, y) = (p, p);
    }

    [GpuDeviceFunction]
    public static void TargetTypedNew(int p)
    {
        FormPair x;
        int y;
        (x, y) = (new() { First = p }, p);
    }

    [GpuDeviceFunction]
    public static void NullableTarget(int p)
    {
        int? x;
        int y;
        (x, y) = (p, p);
    }

    [GpuDeviceFunction]
    public static void PatternInAValue(int p)
    {
        int x;
        bool y;
        (x, y) = (p, p is 1 or 2);
    }

    [GpuDeviceFunction]
    public static void WriteThroughAProperty(FormPair pair)
    {
        int x, y;
        (x, y) = (pair.Doubled = 4, pair.First);
    }

    [GpuDeviceFunction]
    public static void WriteThroughAReference(ref int p)
    {
        int x, y;
        (x, y) = (p, p++);
    }

    [GpuDeviceFunction]
    public static void FieldOfAnObject(FormObject item)
    {
        int y;
        (item.First, y) = (1, 2);
    }

    [GpuDeviceFunction]
    public static void FunctionInAValue(int p)
    {
        int x, y;
        (x, y) = (((System.Func<int, int>)(static v => v + 1))(p), p);
    }

    [GpuDeviceFunction]
    public static void ReferenceInAValue(bool c, int p, int q)
    {
        int x, y;
        (x, y) = (c ? ref p : ref q, p);
    }

    public partial struct Holder
    {
        public int Value;

        [GpuDeviceFunction]
        public void InstanceMethod(int x, int y)
        {
            (x, y) = (y, x);
            Value = x;
        }
    }
}
