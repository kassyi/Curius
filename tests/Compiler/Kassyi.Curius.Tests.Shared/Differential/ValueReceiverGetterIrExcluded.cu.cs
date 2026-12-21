#nullable enable
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A counter after a byte, packed so that the counter is not aligned.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public partial struct ValueReceiverPacked
{
    public byte B;

    public ValueReceiverCounter Inner;
}

/// <summary>
/// The forms of <see cref="ValueReceiverGetterDifferentialKernels"/> that the IR route does not classify as the syntax
/// route does (a getter on a field of a conditional value, a ref assignment as a receiver): their file name does not end
/// in <c>Kernels.cu.cs</c>, so the IR coverage tests that read the differential kernel files leave them out. Every
/// execution path still runs them.
/// </summary>
public static partial class ValueReceiverGetterDifferentialKernels
{
    // The counter in a field of a value: the getter changes the copy of the holder
    [GpuDeviceFunction]
    public static int ReadFieldOfConditional(int t)
    {
        var p = new ValueReceiverHolder { Field = new ValueReceiverCounter { X = t } };
        var q = new ValueReceiverHolder { Field = new ValueReceiverCounter { X = 1000 } };
        int a = (t > 100 ? q : p).Field.Counted;
        return a * 100 + p.Field.X;
    }

    // The same on a packed struct, whose counter is not aligned
    [GpuDeviceFunction]
    public static int ReadPackedConditional(int t)
    {
        var p = new ValueReceiverPacked { B = 1, Inner = new ValueReceiverCounter { X = t } };
        var q = new ValueReceiverPacked { B = 2, Inner = new ValueReceiverCounter { X = 1000 } };
        int a = (t > 100 ? q.Inner : p.Inner).Counted;
        return a * 100 + p.Inner.X;
    }

    // A ref assignment is a variable: `r = ref p` yields p, and the getter writes it
    [GpuDeviceFunction]
    public static int ReadRefAssignment(int t)
    {
        var p = new ValueReceiverCounter { X = t };
        var q = new ValueReceiverCounter { X = 1000 };
        ref var r = ref q;
        int a = (r = ref p).Counted;
        return a * 100 + p.X;
    }

    [GpuDeviceFunction]
    public static int ReadIndexerOfRefAssignment(int t)
    {
        var p = new ValueReceiverCounter { X = t };
        var q = new ValueReceiverCounter { X = 1000 };
        ref var r = ref q;
        int a = (r = ref p)[3];
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void ReadFieldOfConditionalKernel(int[] result) =>
        result[ThreadIndex.X] = ReadFieldOfConditional(ThreadIndex.X);

    [GpuKernel]
    public static void ReadPackedConditionalKernel(int[] result) =>
        result[ThreadIndex.X] = ReadPackedConditional(ThreadIndex.X);

    [GpuKernel]
    public static void ReadRefAssignmentKernel(int[] result) =>
        result[ThreadIndex.X] = ReadRefAssignment(ThreadIndex.X);

    [GpuKernel]
    public static void ReadIndexerOfRefAssignmentKernel(int[] result) =>
        result[ThreadIndex.X] = ReadIndexerOfRefAssignment(ThreadIndex.X);
}
