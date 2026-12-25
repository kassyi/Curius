using System;
using System.Collections.Generic;
using Kassyi.Curius.Core;

namespace MemberCopyYield;

public partial struct Money
{
    public int Cents;

    [GpuOperatorMacro(typeof(Money), nameof(Add))]
    public static Money operator +(Money left, Money right) => throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref Money result, Money left, Money right) => result.Cents = left.Cents + right.Cents;
}

public partial struct Scope : IDisposable
{
    public int[] Log;

    public void Dispose()
    {
        Money c = default;
        c = new Money { Cents = 1 } + new Money { Cents = 2 };
        Log[0] = c.Cents;
    }
}

public static partial class Kernels
{
    [GpuDeviceFunction]
    public static IEnumerable<int> LocalAfter(int[] log)
    {
        int early = Next(1);
        using var scope = new Scope { Log = log };
        yield return Next(early);
        static int Next(int value) => value + 1;
    }

    [GpuDeviceFunction]
    public static IEnumerable<int> LocalBefore(int[] log)
    {
        static int Next(int value) => value + 1;
        using var scope = new Scope { Log = log };
        yield return Next(1);
    }

    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void Consume(int[] log)
    {
        foreach (int value in LocalAfter(log))
        {
            log[1] = value;
        }

        foreach (int value in LocalBefore(log))
        {
            log[2] = value;
        }
    }
}
