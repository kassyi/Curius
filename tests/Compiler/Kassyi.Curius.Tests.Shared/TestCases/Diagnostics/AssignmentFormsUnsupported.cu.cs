using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct DeconstructedPoint
{
    public int X;
    public int Y;

    public void Deconstruct(out int x, out int y)
    {
        x = X;
        y = Y;
    }
}

public struct NullableComputed
{
    private int _stored;

    public int? Value
    {
        get => _stored < 0 ? null : _stored;
        set => _stored = value ?? -1;
    }
}

// CURI0003 at the assignment forms that the device cannot write: each is reported at the construct, not as a C++ error
public static partial class AssignmentFormsUnsupportedKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DeconstructNonTupleKernel(int[] data)
    {
        var point = new DeconstructedPoint { X = data[0], Y = data[1] };
        int x = 0, y = 0;
        (x, y) = point;
        data[2] = x + y;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DeconstructionValueUsedKernel(int[] data)
    {
        int a = data[0], b = data[1];
        data[2] = ((a, b) = (b, a)).Item1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void LiftedComputedPropertyKernel(int[] data)
    {
        var s = new NullableComputed();
        s.Value += 1;
        s.Value ??= 3;
        data[0] = s.Value ?? 0;
    }

    [GpuDeviceFunction]
    public static void SwapIf<T>(ref T a, ref T b, bool swap)
    {
        (a, b) = swap ? (b, a) : (a, b);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void GenericConditionalDeconstructionKernel(int[] data)
    {
        int a = data[0], b = data[1];
        SwapIf(ref a, ref b, a > b);
        data[2] = a;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void TupleCastUserDefinedElementKernel(int[] data)
    {
        var pair = (new ConvertedElement { Value = data[0] }, data[1]);
        long a = 0;
        (_, _) = ((long, long))pair;
        (a, _) = ((long, long))pair;
        data[2] = (int)a;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NestedTupleCastUserDefinedElementKernel(int[] data)
    {
        var pair = ((new ConvertedElement { Value = data[0] }, data[1]), data[2]);
        int tail = 0;
        (long, int) head = default;
        (_, tail) = (((long, int), int))pair;
        (head, _) = (((long, int), int))pair;
        data[3] = (((long, int), int))pair == ((1, 2), 3) ? 1 : 0;
        data[4] = tail + (int)head.Item1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableTupleCastUserDefinedElementKernel(int[] data)
    {
        ((ConvertedElement, int)?, int) pair = ((new ConvertedElement { Value = data[0] }, data[1]), data[2]);
        var (_, tail) = (((long, int)?, int))pair;
        data[3] = (((long, int), int))pair == ((1, 2), 3) ? 1 : 0;
        data[4] = tail;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NestedCastOperandUserDefinedElementKernel(int[] data)
    {
        var pair = (new ConvertedElement { Value = data[0] }, data[1]);
        data[3] = ((double, int))((long, int))pair == (1.0, 2) ? 1 : 0;
    }
}

public struct ConvertedElement
{
    public int Value;

    public static implicit operator long(ConvertedElement element) => element.Value * 10L;
}
