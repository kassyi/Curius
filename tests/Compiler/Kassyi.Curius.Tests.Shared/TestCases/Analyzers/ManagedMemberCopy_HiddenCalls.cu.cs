using System;
using Kassyi.Curius.Core;

namespace MemberCopyHidden;

public partial struct Money
{
    public int Cents;

    [GpuOperatorMacro(typeof(Money), nameof(Add))]
    public static Money operator +(Money left, Money right) => throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref Money result, Money left, Money right) => result.Cents = left.Cents + right.Cents;

    [GpuDeviceFunction]
    public static int Twice(int value)
    {
        Money c = default;
        c = new Money { Cents = value } + new Money { Cents = value };
        return c.Cents;
    }
}

public partial struct Wide
{
    public int V;
    public static implicit operator Wide(int v) => new Wide { V = Money.Twice(v) };
    public static implicit operator int(Wide w) => Money.Twice(w.V);
    public void Deconstruct(out int a, out int b) => a = b = Money.Twice(V);
}

public interface IPrice
{
    int Price { get; }
}

public partial struct Item : IPrice
{
    public int V;
    public int Price => Money.Twice(V);
}

public struct Plain : IPrice
{
    public int V;
    public int Price => V;
}

public static partial class Kernels
{
    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void Reported(int[] log)
    {
        Wide wide = default;
        Wide? maybe = wide;
        log[0] = maybe ?? log[1];
        (int, int) numbers = (3, 4);
        (Wide, int) converted = numbers;
        wide++;
        foreach (Wide each in log) { }
        var (first, second) = wide;
        IPrice price = new Item { V = 3 };
    }

    [GpuKernel]
    public static void NotReported(int[] log)
    {
        int? maybe = log[0];
        log[1] = maybe ?? 1;
        (int, int) numbers = (3, 4);
        (long, int) converted = numbers;
        var item = new Item { V = 3 };
        log[2] = item.Price + nameof(Wide.Deconstruct).Length;
        IPrice price = new Plain { V = 3 };
        foreach (int each in log) { }
        Wide unused = default;
        unused.V++;
    }
}
