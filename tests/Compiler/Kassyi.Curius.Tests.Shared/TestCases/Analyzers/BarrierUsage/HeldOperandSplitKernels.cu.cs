using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

/// <summary>
/// Splits that stand after an argument that is selected by reference, or in an object initializer after a constructor. The
/// function that selects reads memory, and the variable is one of the kernel, so no frame can keep its address.
/// </summary>
public static partial class HeldOperandSplitKernels
{
    public struct Pair
    {
        public int A;
        public int B;
    }

    public struct PairOfPairs
    {
        public Pair First;
        public Pair Last;
    }

    public struct Sum
    {
        public int Value;

        public Sum(ref int target, int value)
        {
            Value = target + value;
        }
    }

    public ref struct LogBox
    {
        public int Value;

        public LogBox(int[] log, int i)
        {
            log[i] = 1;
            Value = 0;
        }
    }

    public struct LogValue
    {
        public int Value;

        public LogValue(int[] log, int i)
        {
            log[i] = 1;
            Value = 0;
        }
    }

    public struct LogOuter
    {
        public Pair In;

        public LogOuter(int[] log, int i)
        {
            log[i] = 1;
            In = default;
        }
    }

    public struct Divided
    {
        public int Value;
        public int Quotient;

        public Divided(int divisor)
        {
            Value = 0;
            Quotient = 1 / divisor;
        }
    }

    public struct Copied
    {
        public int Value;
        public int Other;

        public Copied(int other)
        {
            Value = 0;
            Other = other + 1;
        }
    }

    [GpuDeviceFunction]
    public static int Reduce(int[] shared)
    {
        shared[ThreadIndex.X] = 100;
        Gpu.SyncThreads();
        return 1;
    }

    [GpuDeviceFunction]
    public static ref int Slot(ref Pair cells, int i) => ref (cells.A > i ? ref cells.A : ref cells.B);

    [GpuDeviceFunction]
    public static ref Pair PairSlot(ref PairOfPairs o, int i) => ref (o.First.A > i ? ref o.First : ref o.Last);

    [GpuDeviceFunction]
    public static void Add(ref int target, int value) => target += value;

    [GpuDeviceFunction]
    public static void AddLast(int value, ref int target) => target += value;

    [GpuDeviceFunction]
    public static void AddTwo(ref int target, int first, int second) => target += first + second;

    [GpuDeviceFunction]
    public static int AddValues(int first, int second) => first + second;

    [GpuDeviceFunction]
    public static void Put(out int target, int value) => target = value;

    [GpuDeviceFunction]
    public static int Read(in int target, int value) => target + value;

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        Add(ref Slot(ref h, i), Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void AtomicArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        Gpu.AtomicAdd(ref Slot(ref h, i), Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void OutArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        Put(out Slot(ref h, i), Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void InArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        z[i] = Read(in Slot(ref h, i), Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void InArgumentWithoutKeywordKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        z[i] = Read(Slot(ref h, i), Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void FieldOfRefArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; PairOfPairs o = default;
        Add(ref PairSlot(ref o, i).B, Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ReorderedNamedArgumentsKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        Add(target: ref Slot(ref h, i), value: Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SplitInsideAnOperandKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        Add(ref Slot(ref h, i), 1 + (Reduce(r) * 2));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void TwoSplitsKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        AddTwo(ref Slot(ref h, i), Reduce(r), Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SpanElementOfACallKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        Add(ref r.AsSpan(r[i])[0], Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalThatReadsMemoryKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        Add(ref (z[i] == 0 ? ref r[i] : ref z[i]), Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ConstructorArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        z[i] = new Sum(ref Slot(ref h, i), Reduce(r)).Value;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ShuffleAfterRefArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        Add(ref Slot(ref h, i), Warp.ShuffleXorSync(0xFFFFFFFFu, i, 1));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ConstructorOfRefStructKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = new LogBox(r, i) { Value = Reduce(r) }.Value;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ConstructorOfStructKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = new LogValue(r, i) { Value = Reduce(r) }.Value;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ConstructorWithNestedInitializerKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = new LogOuter(r, i) { In = { B = Reduce(r) } }.In.B;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ConstructorThatThrowsKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = new Divided(z[i]) { Value = Reduce(r) }.Value;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ShuffleAfterConstructorKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = new LogValue(r, i) { Value = Warp.ShuffleXorSync(0xFFFFFFFFu, i, 1) }.Value;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SplitBeforeTheRefArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        AddLast(Reduce(r), ref Slot(ref h, i));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void NamedArgumentsWithTheSplitFirstKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        Add(value: Reduce(r), target: ref Slot(ref h, i));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ElementArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        Add(ref r[i], Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void LocalArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        int x = 5;
        Add(ref x, Reduce(r));
        z[i] = x;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ValueOfARefCallKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X; Pair h = default;
        z[i] = AddValues(Slot(ref h, i), Reduce(r));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalOfLocalsKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        int x = 1, y = 2;
        Add(ref (i > 3 ? ref x : ref y), Reduce(r));
        z[i] = x + y;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ConstructorThatCopiesKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = new Copied(i) { Value = Reduce(r) }.Value;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ImplicitConstructorKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = new Pair { A = i, B = Reduce(r) }.B;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SplitInTheConstructorArgumentKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = new LogValue(r, Reduce(r)) { Value = i }.Value;
    }

    [GpuDeviceFunction]
    public static Pair MakePair(int[] log, int i)
    {
        log[i] = 1;
        return default;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void WithAfterACallKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = (MakePair(r, i) with { B = Reduce(r) }).B;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void WithAfterAMemoryReadKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = (p[i] with { B = Reduce(r) }).A;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void WithThatWritesItsOperandKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        Pair v = default;
        z[i] = (v with { A = (v.B = 3), B = Reduce(r) }).B;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void WithOfALocalKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        Pair v = default;
        z[i] = (v with { A = i, B = Reduce(r) }).B;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void WithOfACreationKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = (new Pair { A = i } with { B = Reduce(r) }).B;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void WithOfACreationThatReadsMemoryKernel(int[] r, int[] z, Pair[] p)
    {
        int i = ThreadIndex.X;
        z[i] = (new Pair { A = r[i] } with { B = Reduce(r) }).A;
    }

    [GpuDeviceFunction]
    public static void WriteThenRead(in int value, Span<int> cells, int[] result)
    {
        cells[ThreadIndex.X] = 5;
        Gpu.SyncThreads();
        result[ThreadIndex.X] = value;
    }

    // The index is read from memory at each resume, with or without the keyword; a parameter keeps its span
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SpanElementArgumentKernel(int[] r, int[] z, Span<int> s)
    {
        int i = ThreadIndex.X;
        WriteThenRead(r.AsSpan()[r[i]], r, z);
        WriteThenRead(in r.AsSpan()[r[i]], r, z);
        WriteThenRead(s[i], s, z);
    }
}
