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
    private const int Threads = 32;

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

    [GpuKernel]
    public static void ArgumentOrderKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = ChangedByALaterArgument(default);
        o[Threads + t] = IncrementedByALaterArgument(default);
        o[2 * Threads + t] = SpanChangedByALaterArgument(data, t);
        o[3 * Threads + t] = ReadWithValue(new OwnCopyCursor { Position = t }, 1);
        o[4 * Threads + t] = ReadAt(data.AsSpan(1), t & 15);
        o[5 * Threads + t] = SumOfASlice(data, t);
    }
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
/// <summary>A ref struct whose primary constructor captures an array.</summary>
public ref partial struct OwnCopyCapturedArray(int[] data)
{
    public static implicit operator OwnCopyCapturedArray(int[] data) => new(data);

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
    private const int Threads = 32;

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
        c.Replace(other);
        Gpu.SyncThreads();
        return c.At(t);
    }

    [GpuDeviceFunction]
    private static int CapturedValueOfAnElement(OwnCopyPrivateBuffer c, int t)
    {
        c.Items[0].Add(t + 1);
        Gpu.SyncThreads();
        return c.Items[0].Value();
    }

    [GpuKernel]
    public static void StackKernel(int[] data, int[] other, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = HeldPointer(default, t);
        o[Threads + t] = ReplacedArray(new OwnCopyArrayCursor { Data = data, Position = 0 }, other, t);
        o[2 * Threads + t] = ReplacedSpanOfAnAlias(data, t);
        o[3 * Threads + t] = RefAssignment(default, t);
        o[4 * Threads + t] = OwnCopyHiddenReader.FieldOfAnUnkeptArgument(data, t);
        o[5 * Threads + t] = OwnCopyHiddenReader.UnkeptArgumentBehindAReference(data, t);
        o[6 * Threads + t] = OwnCopyHiddenReader.UnkeptArgumentWrittenWhole(data, t);
        o[7 * Threads + t] = ReplacedCapturedArray(data, other, t);
        o[8 * Threads + t] = CapturedValueOfAnElement(data, t);
    }
#endif
}
