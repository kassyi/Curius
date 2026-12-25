using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// A field of a by-value ref struct parameter that an operand changes before a suspending call. Each function marked
// "Reported" reads the changed field after the call and is CURI0039; the others read another field
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class ParameterFieldAcrossStatesKernels
{
    private ref partial struct Parts
    {
        public Span<int> D;
        public int X;
        public int Y;
        public Pair P;

        public int Z { get; set; }

        public readonly int Sum => X + Y;

        [GpuDeviceFunction]
        public int Next() => ++X;

        [GpuDeviceFunction]
        public int NextTwice() => Next() + Next();

        [GpuDeviceFunction]
        public int NextByY()
        {
            X += Y;
            return X;
        }

        public int Tick
        {
            get
            {
                X++;
                return X;
            }
        }

        [GpuDeviceFunction]
        public int Clear()
        {
            this = default;
            return 0;
        }

        [GpuDeviceFunction]
        public int CountDown(int n) => n == 0 ? Z : CountDown(n - 1);
    }

    private struct Pair
    {
        public int A;
        public int B;
    }

    [StructLayout(LayoutKind.Explicit)]
    private ref struct Overlapping
    {
        [FieldOffset(0)] public int All;
        [FieldOffset(0)] public short Low;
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
    private static int SameField(Parts c) => Add(c.Y = 7, Wait(100)) + c.Y;

    // Reported
    [GpuDeviceFunction]
    private static int SameNestedField(Parts c) => Add(c.P.A = 7, Wait(100)) + c.P.A;

    // Reported: the outer field holds the changed one
    [GpuDeviceFunction]
    private static int OuterField(Parts c) => Add(c.P.A = 7, Wait(100)) + Read(c.P);

    // Reported: the getter reads the changed field
    [GpuDeviceFunction]
    private static int ReadByGetter(Parts c) => Add(c.Y = 7, Wait(100)) + c.Sum;

    // Reported: the method changes the field through another one
    [GpuDeviceFunction]
    private static int ChangedByMethod(Parts c) => Add(c.NextTwice(), Wait(100)) + c.X;

    // Reported: the method replaces the whole struct
    [GpuDeviceFunction]
    private static int WholeChangedByMethod(Parts c) => Add(c.Clear(), Wait(100)) + c.Y;

    // Reported
    [GpuDeviceFunction]
    private static int SameAutoProperty(Parts c) => Add(c.Z = 7, Wait(100)) + c.Z;

    // Reported: the two fields share their bytes
    [GpuDeviceFunction]
    private static int OverlappingField(Overlapping c) => Add(c.Low = 7, Wait(100)) + c.All;

    // Not reported
    [GpuDeviceFunction]
    private static int OtherField(Parts c) => Add(c.Y = 7, Wait(100)) + c.X + c.D[0];

    // Not reported
    [GpuDeviceFunction]
    private static int OtherNestedField(Parts c) => Add(c.P.A = 7, Wait(100)) + c.P.B;

    // Not reported
    [GpuDeviceFunction]
    private static int OtherAutoProperty(Parts c) => Add(c.Z = 7, Wait(100)) + c.X;

    // Not reported: the method changes another field
    [GpuDeviceFunction]
    private static int OtherFieldThanTheMethodChanges(Parts c) => Add(c.NextTwice(), Wait(100)) + c.Y;

    // Not reported: the method reads the field and changes another one
    [GpuDeviceFunction]
    private static int FieldThatTheMethodReads(Parts c) => Add(c.NextByY(), Wait(100)) + c.Y;

    // Not reported: the getter changes another field
    [GpuDeviceFunction]
    private static int OtherFieldThanTheGetterChanges(Parts c) => Add(c.Tick, Wait(100)) + c.Y;

    // Not reported: the recursive method reads another field and changes none
    [GpuDeviceFunction]
    private static int OtherFieldThanTheRecursionReads(Parts c) => Add(c.Y = 7, Wait(100)) + c.CountDown(2);

    // Not reported: the outer field is replaced as a whole
    [GpuDeviceFunction]
    private static int ReplacedWithTheOuterField(Parts c, Pair p) =>
        Add(c.P.A = 7, Wait(100)) + Read(c.P = p) + c.P.A;

    [GpuDeviceFunction]
    private static int Read(Pair p) => p.A + p.B;

    [GpuKernel]
    public static void CallerKernel(int[] r)
    {
        int sum = SameField(default) + SameNestedField(default) + OuterField(default);
        sum += ReadByGetter(default) + ChangedByMethod(default);
        sum += SameAutoProperty(default) + OverlappingField(default) + OtherField(default) + OtherNestedField(default);
        sum += OtherAutoProperty(default) + ReplacedWithTheOuterField(default, default);
        sum += WholeChangedByMethod(default) + OtherFieldThanTheMethodChanges(default);
        sum += FieldThatTheMethodReads(default);
        sum += OtherFieldThanTheGetterChanges(default) + OtherFieldThanTheRecursionReads(default);
        r[ThreadIndex.X] = sum;
    }
}
