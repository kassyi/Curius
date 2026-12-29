using System;
using System.Collections.Generic;
using Kassyi.Curius.Core;

namespace MemberCopyRepro;

public partial struct Money
{
    public int Cents;

    [GpuOperatorMacro(typeof(Money), nameof(Add))]
    public static Money operator +(Money left, Money right) => throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref Money result, Money left, Money right) => result.Cents = left.Cents + right.Cents;
}

public static partial class Sums
{
    [GpuDeviceFunction]
    public static int Twice(int value)
    {
        Money a = default;
        a.Cents = value;
        Money c = default;
        c = a + a;
        return c.Cents;
    }
}

public struct NotPartial : IDisposable
{
    public int[] Log;
    public void Dispose() => Log[0] = Sums.Twice(3);
}

public static class NotPartialOuter
{
    public partial struct Inner : IDisposable
    {
        public int[] Log;
        public void Dispose() => Log[0] = Sums.Twice(3);
    }
}

// Needs no copy: C# divides as the GPU does
public struct OnlyDivides : IDisposable
{
    public int[] Log;
    public int Two;
    public void Dispose() => Log[0] = 8 / Two;
}

public partial struct Copied : IDisposable
{
    public int[] Log;
    public void Dispose() => Log[0] = Sums.Twice(3);
}

public partial struct WithConstructor
{
    public int V;
    public WithConstructor(int v) => V = Sums.Twice(v);
}

public partial struct WithConversion
{
    public int V;
    public static implicit operator WithConversion(int v) => new WithConversion { V = Sums.Twice(v) };
}

public partial struct WithProperties
{
    public int V;
    public int Copied => Sums.Twice(V);
    public int Backed { get => field + Sums.Twice(V); set; }
}

// Has a copy itself, which runs a constructor that has none
public partial struct Indirect : IDisposable
{
    public int[] Log;
    public void Dispose() => Log[0] = new WithConstructor(3).V;
}

file struct Hidden
{
    public int V;
}

public partial struct NamesHidden : IDisposable
{
    public int[] Log;
    public void Dispose() => Log[0] = Sums.Twice(new Hidden { V = 3 }.V);
}

public struct Key : IComparable<Key>
{
    public int V;
    public int CompareTo(Key other) => Sums.Twice(V - other.V);
}

public static partial class Kernels
{
    [GpuKernel]
    public static void Reported(int[] log)
    {
        using (var a = new NotPartial { Log = log }) { }
        using var b = new NotPartialOuter.Inner { Log = log };
        var c = new WithConstructor(3);
        var d = (WithConversion)4;
        var e = new WithProperties { V = 5 };
        log[1] = e.Backed;
        using (new Indirect { Log = log }) { }
        using (new NamesHidden { Log = log }) { }
        Span<Key> keys = stackalloc Key[2];
        keys.Sort();
        log[2] = c.V + d.V + keys[0].V;
    }

    [GpuKernel]
    public static void NotReported(int[] log)
    {
        using var a = new OnlyDivides { Log = log, Two = 2 };
        using var b = new Copied { Log = log };
        var c = new WithProperties { V = 5 };
        log[1] = c.Copied + nameof(c.Backed).Length + Sums.Twice(4);
    }
}

public partial struct Unassigned : IDisposable
{
    public int[] Log;

    // The macro writes into the storage of its target, which has none here
    public void Dispose()
    {
        Money sum;
        sum = new Money { Cents = 1 } + new Money { Cents = 2 };
        Log[0] = sum.Cents;
    }
}

public static partial class UnassignedKernels
{
    [GpuKernel]
    public static void Reported(int[] log)
    {
        using (new Unassigned { Log = log }) { }
    }
}

public partial struct Initialized : IDisposable
{
    public int[] Log;

    // A macro is expanded only as an assignment statement
    public void Dispose()
    {
        Money sum = new Money { Cents = 1 } + new Money { Cents = 2 };
        Log[0] = sum.Cents;
    }
}

public static partial class InitializedKernels
{
    [GpuKernel]
    public static void Reported(int[] log)
    {
        using (new Initialized { Log = log }) { }
    }
}

public partial struct Asynchronous : IDisposable
{
    public int[] Log;

    // No copy repeats the state machine that C# writes for async code
    public async void Dispose()
    {
        Log[0] = Sums.Twice(3);
        Money sum = default;
        sum = new Money { Cents = 1 } + new Money { Cents = 2 };
        Log[1] = sum.Cents;
    }
}

public static partial class AsynchronousKernels
{
    [GpuKernel]
    public static void Reported(int[] log)
    {
        using (new Asynchronous { Log = log }) { }
    }
}

public static class MoneyExtensions
{
    extension(Money money)
    {
        // The accessor of an extension block is no member of a struct
        public int Doubled
        {
            get
            {
                Money sum = default;
                sum = money + money;
                return sum.Cents;
            }
        }
    }
}

public static partial class ExtensionPropertyKernels
{
    [GpuKernel]
    public static void Reported(int[] log)
    {
        var money = new Money { Cents = 3 };
        log[0] = money.Doubled;
    }
}
