using System;
using Kassyi.Curius.Core;

namespace MemberCopyHost;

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

public static class Host
{
    // Not compiled for the GPU, so only host code can call it
    public static int Describe(int value) => Money.Twice(value);
}

public interface INamed
{
    int Name { get; }
}

public interface IDefaultPrice
{
    int DefaultPrice() => Money.Twice(3);
}

public interface IReadable
{
    int Read();
}

public interface IShows
{
    int Show<T>(T value) where T : struct, IReadable;
}

// Generic code runs the members of the type that the caller gives, although it names those of the interface
public static class Constrained
{
    public static int ReadDefault<T>(T value) where T : struct, IDefaultPrice => value.DefaultPrice();

    public static int ShowPrice<T>(T value) where T : struct, IShows => value.Show(default(Readable));
}

// Its members run on the host only: each calls a method that is not compiled for the GPU
public struct HostNamed : INamed
{
    public int V;
    public int Name => Host.Describe(V);
    public override int GetHashCode() => Host.Describe(V);
    public override bool Equals(object? other) => Host.Describe(V) == 0;
}

public struct DeviceNamed : INamed
{
    public int V;
    public int Name => Money.Twice(V);
}

public struct Readable : IReadable
{
    public int V;
    public int Read() => Money.Twice(V);
}

public struct DefaultPriced : IDefaultPrice
{
    public int V;
}

public struct Exported : IReadable
{
    public int V;

    public Exported(int value) => V = Money.Twice(value);

    public int Price => Money.Twice(V);

    public void Deconstruct(out int a, out int b) => a = b = Money.Twice(V);

    public override int GetHashCode() => Money.Twice(V);

    int IReadable.Read() => Money.Twice(V);

    public string Format() => Host.Describe(V).ToString();

    private int Hidden() => Money.Twice(V);
}

public static partial class Kernels
{
    [GpuKernel, SkipSnapshotConsistency("Sad Path")]
    public static void Boxes(int[] log)
    {
        INamed host = new HostNamed { V = 3 };
        INamed device = new DeviceNamed { V = 3 };
        IDefaultPrice priced = new DefaultPriced { V = 3 };
    }
}
