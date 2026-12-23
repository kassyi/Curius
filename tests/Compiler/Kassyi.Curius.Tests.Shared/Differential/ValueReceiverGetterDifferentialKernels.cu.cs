#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A struct whose getters change it: the receiver of a read must be the one that C# reads them on.</summary>
public partial struct ValueReceiverCounter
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

    public readonly int Peeked => X;

    public int this[int step]
    {
        get
        {
            X += step;
            return X;
        }
    }

    [GpuDeviceFunction]
    public int Add(int step)
    {
        X += step;
        return X;
    }
}

/// <summary>A struct that holds a counter in a field and in an auto property.</summary>
public struct ValueReceiverHolder
{
    public ValueReceiverCounter Field;

    public ValueReceiverCounter Inner { get; set; }
}

/// <summary>
/// Kernels that read a getter or an indexer of a struct on a receiver that C# reads as a value: the result of a
/// conditional expression, an assignment, a cast, an auto property or <see cref="Nullable{T}"/>.Value. The getter
/// changes its receiver, so it must change a copy: the variable the value was taken from keeps what it had. Each
/// device function returns <c>read * 100 + variable</c> for the thread index <c>t</c>, with the counter at <c>t</c>
/// and the other branch at 1000. The condition is false for every thread.
/// </summary>
public static partial class ValueReceiverGetterDifferentialKernels
{
    [GpuDeviceFunction]
    public static int ReadConditional(int t)
    {
        var p = new ValueReceiverCounter { X = t };
        var q = new ValueReceiverCounter { X = 1000 };
        int a = (t > 100 ? q : p).Counted;
        return a * 100 + p.X;
    }

    [GpuDeviceFunction]
    public static int ReadAssignment(int t)
    {
        var p = new ValueReceiverCounter { X = t };
        var q = new ValueReceiverCounter { X = 1000 };
        int a = (p = q).Counted;
        return a * 10000 + p.X;
    }

    [GpuDeviceFunction]
    public static int ReadAutoProperty(int t)
    {
        var h = new ValueReceiverHolder { Inner = new ValueReceiverCounter { X = t } };
        int a = h.Inner.Counted;
        return a * 100 + h.Inner.X;
    }

    [GpuDeviceFunction]
    public static int ReadNullableValue(int t)
    {
        ValueReceiverCounter? opt = new ValueReceiverCounter { X = t };
        int a = opt.Value.Counted;
        return a * 100 + opt.Value.X;
    }

    [GpuDeviceFunction]
    public static int ReadCast(int t)
    {
        var p = new ValueReceiverCounter { X = t };
        int a = ((ValueReceiverCounter)p).Counted;
        return a * 100 + p.X;
    }

    [GpuDeviceFunction]
    public static int CallMethodOnCast(int t)
    {
        var p = new ValueReceiverCounter { X = t };
        int a = ((ValueReceiverCounter)p).Add(7);
        return a * 100 + p.X;
    }

    [GpuDeviceFunction]
    public static int ReadIndexerOfConditional(int t)
    {
        var p = new ValueReceiverCounter { X = t };
        var q = new ValueReceiverCounter { X = 1000 };
        int a = (t > 100 ? q : p)[3];
        return a * 100 + p.X;
    }

    // A ref conditional is a variable: the getter writes the variable it picks
    [GpuDeviceFunction]
    public static int ReadRefConditional(int t)
    {
        var p = new ValueReceiverCounter { X = t };
        var q = new ValueReceiverCounter { X = 1000 };
        int a = (t > 100 ? ref q : ref p).Counted;
        return a * 100 + p.X;
    }

    // A readonly getter writes nothing, so the variable and a copy of it read the same
    [GpuDeviceFunction]
    public static int ReadReadonlyGetterOfConditional(int t)
    {
        var p = new ValueReceiverCounter { X = t };
        var q = new ValueReceiverCounter { X = 1000 };
        int a = (t > 100 ? q : p).Peeked;
        return a * 100 + p.X;
    }

    [GpuKernel]
    public static void ReadConditionalKernel(int[] result) => result[ThreadIndex.X] = ReadConditional(ThreadIndex.X);

    [GpuKernel]
    public static void ReadAssignmentKernel(int[] result) => result[ThreadIndex.X] = ReadAssignment(ThreadIndex.X);

    [GpuKernel]
    public static void ReadAutoPropertyKernel(int[] result) =>
        result[ThreadIndex.X] = ReadAutoProperty(ThreadIndex.X);

    [GpuKernel]
    public static void ReadNullableValueKernel(int[] result) =>
        result[ThreadIndex.X] = ReadNullableValue(ThreadIndex.X);

    [GpuKernel]
    public static void ReadCastKernel(int[] result) => result[ThreadIndex.X] = ReadCast(ThreadIndex.X);

    [GpuKernel]
    public static void CallMethodOnCastKernel(int[] result) =>
        result[ThreadIndex.X] = CallMethodOnCast(ThreadIndex.X);

    [GpuKernel]
    public static void ReadIndexerOfConditionalKernel(int[] result) =>
        result[ThreadIndex.X] = ReadIndexerOfConditional(ThreadIndex.X);

    [GpuKernel]
    public static void ReadRefConditionalKernel(int[] result) =>
        result[ThreadIndex.X] = ReadRefConditional(ThreadIndex.X);

    [GpuKernel]
    public static void ReadReadonlyGetterOfConditionalKernel(int[] result) =>
        result[ThreadIndex.X] = ReadReadonlyGetterOfConditional(ThreadIndex.X);
}
