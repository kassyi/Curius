using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

/// <summary>A ref struct whose field a device function changes in its by-value parameter.</summary>
public ref struct ParameterCursor
{
    public int Position;
}

/// <summary>Two spans that a deconstruction assigns to two variables.</summary>
public ref struct SpanPair
{
    public Span<int> First;
    public Span<int> Second;

    public readonly void Deconstruct(out Span<int> first, out Span<int> second)
    {
        first = First;
        second = Second;
    }
}

[SkipSnapshotConsistency("Analyzer-only case")]
public static partial class CrossBarrierRefStructParameterKernels
{
    // --- Reported: the parameter is changed before a split point and read after it ---

    // CURI0039: the CPU dialects pass the original span again when the state machine resumes
    [GpuDeviceFunction]
    public static int Tail(Span<int> s)
    {
        s = s.Slice(1);
        Gpu.SyncThreads();
        return s[0];
    }

    // CURI0039: the same in a kernel
    [GpuKernel]
    public static void SlicedSpanKernel(Span<int> sp, int[] o)
    {
        int tid = ThreadIndex.X;
        sp = sp.Slice(1);
        Gpu.SyncThreads();
        o[tid] = sp[0];
    }

    // CURI0039: the slice after the barrier reaches the barrier of the next iteration through the back edge
    [GpuDeviceFunction]
    public static int SumOfHeads(ReadOnlySpan<int> rs, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            sum += rs[0];
            Gpu.SyncThreads();
            rs = rs.Slice(1);
        }

        return sum;
    }

    [GpuDeviceFunction]
    public static int Broadcast(int value) => Warp.ShuffleSync(0xFFFFFFFFu, value, 0);

    [GpuDeviceFunction]
    public static void Advance(ref Span<int> s) => s = s.Slice(1);

    // CURI0039: a ref argument changes the parameter before a call that suspends
    [GpuDeviceFunction]
    public static int AdvanceThenBroadcast(Span<int> s)
    {
        Advance(ref s);
        int broadcast = Broadcast(ThreadIndex.X);
        return s[0] + broadcast;
    }

    [GpuDeviceFunction]
    public static SpanPair Pair(Span<int> first, Span<int> second) => new() { First = first, Second = second };

    // CURI0039: a conditional value is assigned to the parameter
    [GpuDeviceFunction]
    public static int SliceIf(Span<int> s, bool skip)
    {
        s = skip ? s.Slice(1) : s;
        Gpu.SyncThreads();
        return s[0];
    }

    // CURI0039: a deconstruction writes the parameter
    [GpuDeviceFunction]
    public static int SwapThenRead(Span<int> s, Span<int> other)
    {
        (s, other) = Pair(other, s);
        Gpu.SyncThreads();
        return s[0];
    }

    // CURI0039: a field of a ref struct parameter is part of its value
    [GpuDeviceFunction]
    public static int MoveCursor(ParameterCursor cursor)
    {
        cursor.Position++;
        Gpu.SyncThreads();
        return cursor.Position;
    }

    // CURI0039: a conditional value is assigned to a field of the parameter
    [GpuDeviceFunction]
    public static int PlaceCursor(ParameterCursor cursor, bool skip)
    {
        cursor.Position = skip ? 1 : 2;
        Gpu.SyncThreads();
        return cursor.Position;
    }

    // --- Not reported ---

    // Read only: the CPU dialects pass the same span again, which is the value the parameter still holds
    [GpuDeviceFunction]
    public static int ReadAcrossBarrier(Span<int> s)
    {
        s[0] = 1;
        Gpu.SyncThreads();
        return s[0] + s.Length;
    }

    // Changed only after the last split point
    [GpuDeviceFunction]
    public static int SliceAfterBarrier(Span<int> s)
    {
        Gpu.SyncThreads();
        s = s.Slice(1);
        return s[0];
    }

    // Changed before the split point but not read after it
    [GpuDeviceFunction]
    public static void SliceBeforeBarrierOnly(Span<int> s, int[] o)
    {
        s = s.Slice(1);
        o[0] = s[0];
        Gpu.SyncThreads();
        o[1] = 0;
    }

    // Assigned again after the split point before it is read
    [GpuDeviceFunction]
    public static int ReassignedAfterBarrier(Span<int> s, Span<int> other)
    {
        s = s.Slice(1);
        Gpu.SyncThreads();
        s = other;
        return s[0];
    }

    // A ref parameter refers to the caller's variable, which the CPU dialects pass again
    [GpuDeviceFunction]
    public static int SliceByReference(ref Span<int> s)
    {
        s = s.Slice(1);
        Gpu.SyncThreads();
        return s[0];
    }

    // --- Reported: the lowering reads the receiver after the call that suspends in its argument ---

    // CURI0039: Broadcast runs first, then the indexer reads the parameter, which is the original span again
    [GpuDeviceFunction]
    public static int IndexBySuspendingCall(Span<int> s)
    {
        s = s.Slice(1);
        return s[Broadcast(0)];
    }

    // CURI0039: the receiver of Slice is read after Broadcast, before the assignment writes the parameter
    [GpuDeviceFunction]
    public static int SliceBySuspendingCall(Span<int> s)
    {
        s = s.Slice(1);
        s = s.Slice(Broadcast(0));
        return s[0];
    }

    [GpuDeviceFunction]
    public static int HeadAfterBarrier(Span<int> x)
    {
        Gpu.SyncThreads();
        return x[0];
    }

    // CURI0039: every resume runs the call again with its identifier arguments, here the original span
    [GpuDeviceFunction]
    public static int PassToSuspendingCall(Span<int> s)
    {
        s = s.Slice(1);
        return HeadAfterBarrier(s);
    }

    // CURI0039: a local span read by the indexer after Broadcast would have to be kept in the frame
    [GpuDeviceFunction]
    public static int IndexLocalBySuspendingCall(Span<int> s)
    {
        Span<int> tail = s.Slice(1);
        return tail[Broadcast(0)];
    }

    // --- Reported: a property changes the parameter ---

    // CURI0039: a property setter
    [GpuDeviceFunction]
    public static int SetProperty(PropertyCursor cursor)
    {
        cursor.Value = 1;
        Gpu.SyncThreads();
        return cursor.Value;
    }

    // CURI0039: an increment calls the setter
    [GpuDeviceFunction]
    public static int IncrementProperty(PropertyCursor cursor)
    {
        cursor.Value++;
        Gpu.SyncThreads();
        return cursor.Value;
    }

    // CURI0039: a conditional value is assigned through the setter
    [GpuDeviceFunction]
    public static int SetPropertyIf(PropertyCursor cursor, bool skip)
    {
        cursor.Value = skip ? 1 : 2;
        Gpu.SyncThreads();
        return cursor.Value;
    }

    // CURI0039: a getter that is not readonly may change the struct
    [GpuDeviceFunction]
    public static int ReadAdvancingProperty(PropertyCursor cursor)
    {
        int next = cursor.Next;
        Gpu.SyncThreads();
        return cursor.Value + next;
    }

    // CURI0039: rebinding a ref field changes the parameter
    [GpuDeviceFunction]
    public static int RebindRefField(RefFieldHolder holder)
    {
        holder.Target = ref holder.Other;
        Gpu.SyncThreads();
        return holder.Target;
    }

    // --- Not reported ---

    // The parameter is not changed, so the indexer reads the same span after Broadcast
    [GpuDeviceFunction]
    public static int IndexUnchangedBySuspendingCall(Span<int> s) => s[Broadcast(0)];

    // The lowering evaluates the argument s[0] once, before the call suspends
    [GpuDeviceFunction]
    public static int BroadcastHead(Span<int> s)
    {
        s = s.Slice(1);
        return Broadcast(s[0]);
    }

    // The shuffle publishes s[0] before it splits
    [GpuDeviceFunction]
    public static int ShuffleHead(Span<int> s)
    {
        s = s.Slice(1);
        return Warp.ShuffleSync(0xFFFFFFFFu, s[0], 0);
    }

    // A readonly getter does not change the struct
    [GpuDeviceFunction]
    public static int ReadProperty(PropertyCursor cursor)
    {
        int value = cursor.Value;
        Gpu.SyncThreads();
        return cursor.Value + value;
    }

    // Writing through a ref field changes the referenced variable, not the parameter
    [GpuDeviceFunction]
    public static int WriteThroughRefField(RefFieldHolder holder)
    {
        holder.Target = 1;
        Gpu.SyncThreads();
        return holder.Target;
    }

    // The same with an increment
    [GpuDeviceFunction]
    public static int IncrementThroughRefField(RefFieldHolder holder)
    {
        holder.Target++;
        Gpu.SyncThreads();
        return holder.Target;
    }

    // The same with a conditional value
    [GpuDeviceFunction]
    public static int WriteThroughRefFieldIf(RefFieldHolder holder, bool skip)
    {
        holder.Target = skip ? 1 : 2;
        Gpu.SyncThreads();
        return holder.Target;
    }

    // --- Reported: conditional flow captures, suspending ref/receiver mutations, conditional ref field rebinding (#1004) ---

    // CURI0039: the receiver s is captured before the conditional split and read by the indexer after it (#1004)
    [GpuDeviceFunction]
    public static int IndexByConditionalSuspendingCall(Span<int> s, bool c)
    {
        s = s.Slice(1);
        return s[c ? 0 : Broadcast(0)];
    }

    // CURI0039: the receiver s of Slice is captured before the conditional split and read after it, before s is written (#1004)
    [GpuDeviceFunction]
    public static int SliceByConditionalSuspendingCall(Span<int> s, bool c)
    {
        s = s.Slice(1);
        s = s.Slice(c ? 0 : Broadcast(0));
        return s[0];
    }

    // CURI0039: the element location s[0] is evaluated after the conditional split (#1004)
    [GpuDeviceFunction]
    public static void WriteElementByConditionalSuspendingCall(Span<int> s, bool c)
    {
        s = s.Slice(1);
        s[0] = c ? 1 : Broadcast(99);
    }

    // CURI0039: a local span captured before a conditional split is read after it (#1004)
    [GpuDeviceFunction]
    public static int IndexLocalByConditionalSuspendingCall(Span<int> s, bool c)
    {
        Span<int> tail = s.Slice(1);
        return tail[c ? 0 : Broadcast(0)];
    }

    [GpuDeviceFunction]
    public static void AdvanceAndSync(ref Span<int> s)
    {
        s = s.Slice(1);
        Gpu.SyncThreads();
    }

    // CURI0039: a suspending callee that takes ref s may change s before its barrier and receives the reset parameter on resume (#1004)
    [GpuDeviceFunction]
    public static int PassRefToSuspendingCallee(Span<int> s)
    {
        AdvanceAndSync(ref s);
        return s[0];
    }

    // CURI0039: a mutating suspending instance method changes the struct before its barrier and is called again on resume (#1004)
    [GpuDeviceFunction]
    public static int CallMutatingSuspendingMethod(SuspendingCursor cursor)
    {
        cursor.AdvanceAndSync();
        return cursor.Position;
    }

    // CURI0039: conditional rebinding of a ref field changes the parameter (#1004)
    [GpuDeviceFunction]
    public static int RebindRefFieldIf(RefFieldHolder holder, bool skip)
    {
        holder.Target = ref (skip ? ref holder.Other : ref holder.Target);
        Gpu.SyncThreads();
        return holder.Target;
    }

    // Not reported: the left operand, which reads the sliced span, runs before the Broadcast split (#1535)
    [GpuDeviceFunction]
    public static int ConditionalReadSpanBeforeBroadcast(Span<int> s, bool c)
    {
        s = s.Slice(1);
        return (c ? s[0] : 0) + Broadcast(0);
    }

    // Not reported: the left operand, which reads the sliced local span, runs before the Broadcast split (#1535)
    [GpuDeviceFunction]
    public static int ConditionalReadLocalSpanBeforeBroadcast(Span<int> s, bool c)
    {
        Span<int> tail = s.Slice(1);
        return (c ? tail[0] : 0) + Broadcast(0);
    }

    // CURI0039: ternary element ref assignment where one branch mutates sliced span across Broadcast (#1004), and CURI0062: the bounds check of s[0] would run after Broadcast writes
    [GpuDeviceFunction]
    public static void ConditionalRefAssignSpanAcrossBroadcast(Span<int> s, Span<int> other, bool c)
    {
        s = s.Slice(1);
        (c ? ref s[0] : ref other[0]) = Broadcast(99);
    }

    // CURI0039: multi-branch ref ternary mutation marks all captured parameter targets as changed (#1004)
    [GpuDeviceFunction]
    public static int MultiBranchRefCapturePropertyMutation(PropertyCursor a, PropertyCursor b, bool c)
    {
        (c ? ref a.Position : ref b.Position) = 1;
        Gpu.SyncThreads();
        return a.Position;
    }

    // --- Not reported (#1004 controls) ---

    // A non-suspending call that mutates ref s without any subsequent barrier
    [GpuDeviceFunction]
    public static int AdvanceWithoutBarrier(Span<int> s)
    {
        Advance(ref s);
        return s[0];
    }

    // A readonly suspending instance method does not mutate the parameter
    [GpuDeviceFunction]
    public static int CallReadOnlySuspendingMethod(SuspendingCursor cursor) => cursor.ReadAndSync();

    // --- Reported: the index of the target of ??= replaces the parameter before the split of the value ---

    // CURI0039: C# selects the element of the first span, which is written after the shuffle
    [GpuDeviceFunction]
    public static void CoalesceElementOfReplacedSpan(Span<int?> s, Span<int?> other)
    {
        s[(s = other).Length * 0 + 1] ??= Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    // CURI0039: the same where the left operand of the value, which runs only for a null element, writes a local
    [GpuDeviceFunction]
    public static int CoalesceElementOfReplacedSpanCounted(Span<int?> s, Span<int?> other)
    {
        int count = 0;
        s[(s = other).Length * 0 + 1] ??= (count = 1) + Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
        return count;
    }
}

/// <summary>A ref struct with a readonly getter and a setter, and a getter that changes it.</summary>
public ref struct PropertyCursor
{
    public int Position;

    public int Value { readonly get => Position; set => Position = value; }

    public int Next => ++Position;
}

/// <summary>A ref struct whose ref fields refer to variables outside it.</summary>
public ref struct RefFieldHolder
{
    public ref int Target;
    public ref int Other;
}

/// <summary>A ref struct with a mutating suspending method and a readonly suspending method.</summary>
public ref partial struct SuspendingCursor
{
    public int Position;

    [GpuDeviceFunction]
    public void AdvanceAndSync()
    {
        Position++;
        Gpu.SyncThreads();
    }

    [GpuDeviceFunction]
    public readonly int ReadAndSync()
    {
        Gpu.SyncThreads();
        return Position;
    }
}
