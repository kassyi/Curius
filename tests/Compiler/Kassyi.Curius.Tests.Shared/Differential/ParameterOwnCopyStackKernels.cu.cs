#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The caller changes a parameter while it passes it, or passes a value that no variable of its own holds. The copy of
/// the argument lives across the suspending call, which a state machine cannot hold, so the kernels are built only
/// where the CPU paths can run them on stacks.
/// </summary>
[SkipSnapshotConsistency("Built only where the CPU paths can run the kernels on stacks, and on CUDA")]
public static partial class OwnCopyArgumentOrderKernels
{
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS || CURIUS_CUDA
    [GpuDeviceFunction]
    private static int Next(ref int value) => ++value;

    [GpuDeviceFunction]
    private static int ReadWithValue(OwnCopyCursor x, int value)
    {
        Gpu.SyncThreads();
        return x.Position * 10 + value;
    }

    [GpuDeviceFunction]
    private static int ChangedByALaterArgument(OwnCopyCursor c)
    {
        c.Position = 4;
        return ReadWithValue(c, Next(ref c.Position));
    }

    [GpuDeviceFunction]
    private static int ReadSpanWithValue(OwnCopyReader x, int value, int t)
    {
        Gpu.SyncThreads();
        return x.Position * 10 + value + x.Data[t];
    }

    [GpuDeviceFunction]
    private static int SpanChangedByALaterArgument(OwnCopyReader c, int t)
    {
        c.Position = 4;
        return ReadSpanWithValue(c, Next(ref c.Position), t);
    }

    [GpuDeviceFunction]
    private static int IncrementedByALaterArgument(OwnCopyCursor c)
    {
        c.Position = 4;
        return ReadWithValue(c, c.Position++);
    }

    [GpuDeviceFunction]
    private static int ReadAt(Span<int> s, int i)
    {
        Gpu.SyncThreads();
        return s[i];
    }

    // The loop walks a span that no local names
    [GpuDeviceFunction]
    private static int SumOfASlice(int[] data, int t)
    {
        int sum = 0;
        foreach (int e in data.AsSpan(t & 15, 2))
        {
            sum += e;
            Gpu.SyncThreads();
        }

        return sum;
    }

    // [WHY] One kernel for each form: a kernel runs on stacks as a whole, so one form would hide another that is missed
    [GpuKernel]
    public static void ChangedByALaterArgumentKernel(int[] o) =>
        o[ThreadIndex.X] = ChangedByALaterArgument(default);

    [GpuKernel]
    public static void IncrementedByALaterArgumentKernel(int[] o) =>
        o[ThreadIndex.X] = IncrementedByALaterArgument(default);

    [GpuKernel]
    public static void SpanChangedByALaterArgumentKernel(int[] data, int[] o) =>
        o[ThreadIndex.X] = SpanChangedByALaterArgument(data, ThreadIndex.X);

    [GpuKernel]
    public static void NewArgumentKernel(int[] o) =>
        o[ThreadIndex.X] = ReadWithValue(new OwnCopyCursor { Position = ThreadIndex.X }, 1);

    [GpuKernel]
    public static void SlicedArgumentKernel(int[] data, int[] o) =>
        o[ThreadIndex.X] = ReadAt(data.AsSpan(1), ThreadIndex.X & 15);

    [GpuKernel]
    public static void SumOfASliceKernel(int[] data, int[] o) =>
        o[ThreadIndex.X] = SumOfASlice(data, ThreadIndex.X);
#endif
}

#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS || CURIUS_CUDA
/// <summary>
/// A ref struct whose private field has a type that only its own functions reach: the frame of a function of another
/// class cannot keep a parameter of it.
/// </summary>
public ref partial struct OwnCopyHiddenReader
{
    public Span<int> Data;
    public int Position;
    private Hidden _hidden;

    private struct Hidden
    {
        public int Value;
    }

    public static implicit operator OwnCopyHiddenReader(int[] data) =>
        new() { Data = data, Position = 0, _hidden = new Hidden { Value = 0 } };

    [GpuDeviceFunction]
    private static int PassOn(ref OwnCopyHiddenReader x, int t) => OwnCopyStackKernels.ReadHidden(x, ref x.Position, t);

    [GpuDeviceFunction]
    public static int FieldOfAnUnkeptArgument(OwnCopyHiddenReader c, int t)
    {
        c.Position = 4;
        return OwnCopyStackKernels.ReadHidden(c, ref c.Position, t);
    }

    [GpuDeviceFunction]
    public static int UnkeptArgumentBehindAReference(OwnCopyHiddenReader c, int t)
    {
        c.Position = 4;
        return PassOn(ref c, t);
    }

    [GpuDeviceFunction]
    public static int UnkeptArgumentWrittenWhole(OwnCopyHiddenReader c, int t)
    {
        c.Position = 4;
        return OwnCopyStackKernels.ReadHiddenBesideItsVariable(c, ref c, t) + c._hidden.Value;
    }
}

#nullable disable
/// <summary>
/// A ref struct whose primary constructor captures an array, beside a value: a frame keeps no part of a parameter
/// without one, whatever its body changes.
/// </summary>
public ref partial struct OwnCopyCapturedArray(int[] data)
{
    public int Position;

    public static implicit operator OwnCopyCapturedArray(int[] data) => new(data) { Position = 0 };

    [GpuDeviceFunction]
    public void Replace(int[] other) => data = other;

    [GpuDeviceFunction]
    public readonly int At(int i) => data[i];
}
#nullable enable

/// <summary>A struct whose primary constructor captures a value.</summary>
public partial struct OwnCopyCapturedValue(int n)
{
    [GpuDeviceFunction]
    public void Add(int by) => n += by;

    [GpuDeviceFunction]
    public readonly int Value() => n;
}

[InlineArray(2)]
public struct OwnCopyCapturedValues
{
    private OwnCopyCapturedValue _element;
}

/// <summary>A ref struct with a private buffer, which no frame keeps, beside an inline array.</summary>
public unsafe ref struct OwnCopyPrivateBuffer
{
    private fixed int _buffer[2];
    public Span<int> Data;
    public OwnCopyCapturedValues Items;

    public static implicit operator OwnCopyPrivateBuffer(int[] data) => new() { Data = data, Items = default };
}
#endif

/// <summary>
/// Changes of a by-value parameter that a state machine cannot keep: a pointer held across a barrier, an array or a
/// span replaced as a whole, a <c>ref</c> local bound again.
/// </summary>
[SkipSnapshotConsistency("Built only where the CPU paths can run the kernels on stacks, and on CUDA")]
public static unsafe partial class OwnCopyStackKernels
{
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS || CURIUS_CUDA
    // C# allows this form of a by-value parameter only in an unsafe context (CS8167)
    [GpuDeviceFunction]
    private static int RefAssignment(OwnCopyCursor c, int t)
    {
        ref int z = ref c.Cells[1];
        (z = ref c.Cells[0]) = t + 1;
        Gpu.SyncThreads();
        return c.Cells[0] * 10 + c.Cells[1];
    }

    [GpuDeviceFunction]
    private static int HeldPointer(OwnCopyCursor c, int t)
    {
        int* q = c.Buffer;
        q[0] = t + 1;
        Gpu.SyncThreads();
        q[0]++;
        Gpu.SyncThreads();
        return c.Buffer[0];
    }

    [GpuDeviceFunction]
    private static int ReplacedArray(OwnCopyArrayCursor c, int[] other, int t)
    {
        c.Position = t;
        c.Data = other;
        Gpu.SyncThreads();
        return c.Position + c.Data[t];
    }

    [GpuDeviceFunction]
    private static int ReplaceAfterWrite(OwnCopyReader x, ref int p, int t)
    {
        p = 9;
        Gpu.SyncThreads();
        int r = x.Position * 10 + p + x.Data[t];
        x.Data = default;
        return r + x.Data.Length;
    }

    [GpuDeviceFunction]
    private static int ReplacedSpanOfAnAlias(OwnCopyReader c, int t)
    {
        c.Position = 4;
        return ReplaceAfterWrite(c, ref c.Position, t);
    }

    [GpuDeviceFunction]
    public static int ReadHidden(OwnCopyHiddenReader x, ref int p, int t)
    {
        p = 9;
        Gpu.SyncThreads();
        return x.Position * 10 + p + x.Data[t];
    }

    [GpuDeviceFunction]
    public static int ReadHiddenBesideItsVariable(OwnCopyHiddenReader x, ref OwnCopyHiddenReader y, int t)
    {
        y.Position = 77;
        Gpu.SyncThreads();
        return x.Position + x.Data[t];
    }

    [GpuDeviceFunction]
    private static int ReplacedCapturedArray(OwnCopyCapturedArray c, int[] other, int t)
    {
        c.Position = t;
        c.Replace(other);
        Gpu.SyncThreads();
        return c.Position + c.At(t);
    }

    [GpuDeviceFunction]
    private static int CapturedValueOfAnElement(OwnCopyPrivateBuffer c, int t)
    {
        c.Items[0].Add(t + 1);
        Gpu.SyncThreads();
        return c.Items[0].Value();
    }

    // [WHY] One kernel for each form: a kernel runs on stacks as a whole, so one form would hide another that is missed
    [GpuKernel]
    public static void HeldPointerKernel(int[] o) =>
        o[ThreadIndex.X] = HeldPointer(default, ThreadIndex.X);

    [GpuKernel]
    public static void ReplacedArrayKernel(int[] data, int[] other, int[] o) =>
        o[ThreadIndex.X] = ReplacedArray(new OwnCopyArrayCursor { Data = data, Position = 0 }, other, ThreadIndex.X);

    [GpuKernel]
    public static void ReplacedSpanOfAnAliasKernel(int[] data, int[] o) =>
        o[ThreadIndex.X] = ReplacedSpanOfAnAlias(data, ThreadIndex.X);

    [GpuKernel]
    public static void RefAssignmentKernel(int[] o) =>
        o[ThreadIndex.X] = RefAssignment(default, ThreadIndex.X);

    [GpuKernel]
    public static void FieldOfAnUnkeptArgumentKernel(int[] data, int[] o) =>
        o[ThreadIndex.X] = OwnCopyHiddenReader.FieldOfAnUnkeptArgument(data, ThreadIndex.X);

    [GpuKernel]
    public static void UnkeptArgumentBehindAReferenceKernel(int[] data, int[] o) =>
        o[ThreadIndex.X] = OwnCopyHiddenReader.UnkeptArgumentBehindAReference(data, ThreadIndex.X);

    [GpuKernel]
    public static void UnkeptArgumentWrittenWholeKernel(int[] data, int[] o) =>
        o[ThreadIndex.X] = OwnCopyHiddenReader.UnkeptArgumentWrittenWhole(data, ThreadIndex.X);

    [GpuKernel]
    public static void ReplacedCapturedArrayKernel(int[] data, int[] other, int[] o) =>
        o[ThreadIndex.X] = ReplacedCapturedArray(data, other, ThreadIndex.X);

    [GpuKernel]
    public static void CapturedValueOfAnElementKernel(int[] data, int[] o) =>
        o[ThreadIndex.X] = CapturedValueOfAnElement(data, ThreadIndex.X);
#endif
}
