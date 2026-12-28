using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// A reference inside a by-value ref struct parameter, which the frame cannot keep, that an operand replaces before a
// suspending call. Each function marked "Reported" reads the replaced part after the call and is CURI0039; the others
// read another part, or a value, which the frame keeps
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class ParameterFieldAcrossStatesKernels
{
    private ref partial struct Parts
    {
        public Span<int> X;
        public Span<int> Y;
        public Pair P;
        public int N;

        public Span<int> Z { get; set; }

        public readonly int Sum => X[0] + Y[0];

        [GpuDeviceFunction]
        public int Next()
        {
            X = X.Slice(1);
            return X[0];
        }

        [GpuDeviceFunction]
        public int NextTwice() => Next() + Next();

        [GpuDeviceFunction]
        public int NextByY()
        {
            X = Y;
            return X[0];
        }

        public int Tick
        {
            get
            {
                X = X.Slice(1);
                return X[0];
            }
        }

        [GpuDeviceFunction]
        public int Clear()
        {
            this = default;
            return 0;
        }

        [GpuDeviceFunction]
        public int CountDown(int n) => n == 0 ? Z[0] : CountDown(n - 1);
    }

    private ref struct Pair
    {
        public Span<int> A;
        public Span<int> B;
    }

    [StructLayout(LayoutKind.Explicit)]
    private ref struct Overlapping
    {
        [FieldOffset(0)] public Span<int> All;
        [FieldOffset(0)] public Span<int> Low;
        [FieldOffset(16)] public int N;
    }

    [GpuDeviceFunction]
    private static int Wait(int value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuDeviceFunction]
    private static int Add(int a, int b) => a + b;

    // Reported
    [GpuDeviceFunction]
    private static int SameField(Parts c) => Add((c.Y = c.X)[0], Wait(100)) + c.Y[0];

    // Reported
    [GpuDeviceFunction]
    private static int SameNestedField(Parts c) => Add((c.P.A = c.X)[0], Wait(100)) + c.P.A[0];

    // Reported: the outer field holds the replaced one
    [GpuDeviceFunction]
    private static int OuterField(Parts c) => Add((c.P.A = c.X)[0], Wait(100)) + Read(c.P);

    // Reported: the getter reads the replaced field
    [GpuDeviceFunction]
    private static int ReadByGetter(Parts c) => Add((c.Y = c.X)[0], Wait(100)) + c.Sum;

    // Reported: the method replaces the field through another one
    [GpuDeviceFunction]
    private static int ChangedByMethod(Parts c) => Add(c.NextTwice(), Wait(100)) + c.X[0];

    // Reported: the method replaces the whole struct
    [GpuDeviceFunction]
    private static int WholeChangedByMethod(Parts c) => Add(c.Clear(), Wait(100)) + c.Y[0];

    // Reported
    [GpuDeviceFunction]
    private static int SameAutoProperty(Parts c) => Add((c.Z = c.X)[0], Wait(100)) + c.Z[0];

    // Reported: the two fields share their bytes
    [GpuDeviceFunction]
    private static int OverlappingField(Overlapping c, Span<int> s) => Add((c.Low = s)[0], Wait(100)) + c.All[0];

    // Not reported
    [GpuDeviceFunction]
    private static int OtherField(Parts c) => Add((c.Y = c.X)[0], Wait(100)) + c.X[0] + c.P.A[0];

    // Not reported
    [GpuDeviceFunction]
    private static int OtherNestedField(Parts c) => Add((c.P.A = c.X)[0], Wait(100)) + c.P.B[0];

    // Not reported
    [GpuDeviceFunction]
    private static int OtherAutoProperty(Parts c) => Add((c.Z = c.X)[0], Wait(100)) + c.X[0];

    // Not reported: the method replaces another field
    [GpuDeviceFunction]
    private static int OtherFieldThanTheMethodChanges(Parts c) => Add(c.NextTwice(), Wait(100)) + c.Y[0];

    // Not reported: the method reads the field and replaces another one
    [GpuDeviceFunction]
    private static int FieldThatTheMethodReads(Parts c) => Add(c.NextByY(), Wait(100)) + c.Y[0];

    // Not reported: the getter replaces another field
    [GpuDeviceFunction]
    private static int OtherFieldThanTheGetterChanges(Parts c) => Add(c.Tick, Wait(100)) + c.Y[0];

    // Not reported: the recursive method reads another field and replaces none
    [GpuDeviceFunction]
    private static int OtherFieldThanTheRecursionReads(Parts c) =>
        Add((c.Y = c.X)[0], Wait(100)) + c.CountDown(2);

    // Not reported: the outer field is replaced as a whole
    [GpuDeviceFunction]
    private static int ReplacedWithTheOuterField(Parts c, Pair p) =>
        Add((c.P.A = c.X)[0], Wait(100)) + Read(c.P = p) + c.P.A[0];

    // Not reported: the frame keeps the value, whatever happens to the spans beside it
    [GpuDeviceFunction]
    private static int ValueBesideAReplacedField(Parts c) =>
        Add((c.Y = c.X)[0] + (c.N = 7), Wait(100)) + c.N;

    // Not reported: the frame keeps the value that the method replaces with the whole struct
    [GpuDeviceFunction]
    private static int ValueOfTheWholeChangedByMethod(Parts c) => Add(c.Clear(), Wait(100)) + c.N;

    // Not reported: no span is replaced, so the frame keeps every change, also of a struct whose fields may overlap
    [GpuDeviceFunction]
    private static int ValueOfAnOverlappingStruct(Overlapping c) => Add(c.N = 7, Wait(100)) + c.N;

    [GpuDeviceFunction]
    private static int Read(Pair p) => p.A[0] + p.B[0];

    private partial struct Keyed
    {
        public int Key;
        public int[] Data;

        [GpuDeviceFunction]
        public int Set() => Key = 9;
    }

    // Its elements contain a reference, so it comes again as a whole
    [InlineArray(2)]
    private struct KeyedArray
    {
        private Keyed _element;
    }

    private ref struct ArrayParts
    {
        public Span<int> X;
        public KeyedArray Items;
        public int N;
    }

    [GpuDeviceFunction]
    private static int Set(ref int value) => value = 9;

    // Reported
    [GpuDeviceFunction]
    private static int ElementAssigned(ArrayParts c) => Add(c.Items[1].Key = 9, Wait(100)) + c.Items[1].Key;

    // Reported
    [GpuDeviceFunction]
    private static int ElementIncremented(ArrayParts c) => Add(c.Items[1].Key++, Wait(100)) + c.Items[1].Key;

    // Reported
    [GpuDeviceFunction]
    private static int ElementPassedByRef(ArrayParts c) => Add(Set(ref c.Items[1].Key), Wait(100)) + c.Items[1].Key;

    // Reported
    [GpuDeviceFunction]
    private static int ElementChangedByMethod(ArrayParts c) => Add(c.Items[1].Set(), Wait(100)) + c.Items[1].Key;

    // Not reported
    [GpuDeviceFunction]
    private static int ElementOnlyRead(ArrayParts c) => Add(c.Items[1].Key, Wait(100)) + c.Items[1].Key;

    // Not reported: another part is read after the call
    [GpuDeviceFunction]
    private static int ValueBesideAChangedElement(ArrayParts c) => Add(c.Items[1].Key = 9, Wait(100)) + c.N + c.X[0];

    // Not reported: the element is assigned after the call
    [GpuDeviceFunction]
    private static int ElementAssignedAfterTheCall(ArrayParts c)
    {
        c.Items[1].Key = Wait(9);
        return c.Items[1].Key;
    }

    [GpuKernel]
    public static void ElementCallerKernel(int[] r)
    {
        int sum = ElementAssigned(default) + ElementIncremented(default) + ElementPassedByRef(default);
        sum += ElementChangedByMethod(default) + ElementOnlyRead(default);
        sum += ValueBesideAChangedElement(default) + ElementAssignedAfterTheCall(default);
        r[ThreadIndex.X] = sum;
    }

    [GpuKernel]
    public static void CallerKernel(int[] r)
    {
        int sum = SameField(default) + SameNestedField(default) + OuterField(default);
        sum += ReadByGetter(default) + ChangedByMethod(default);
        sum += SameAutoProperty(default) + OverlappingField(default, r);
        sum += OtherField(default) + OtherNestedField(default);
        sum += OtherAutoProperty(default) + ReplacedWithTheOuterField(default, default);
        sum += WholeChangedByMethod(default) + OtherFieldThanTheMethodChanges(default);
        sum += FieldThatTheMethodReads(default);
        sum += OtherFieldThanTheGetterChanges(default) + OtherFieldThanTheRecursionReads(default);
        sum += ValueBesideAReplacedField(default) + ValueOfTheWholeChangedByMethod(default);
        sum += ValueOfAnOverlappingStruct(default);
        r[ThreadIndex.X] = sum;
    }
}
