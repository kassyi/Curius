// ReSharper disable All
using System;
using System.Collections.Generic;
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>A value whose operator exists only as a macro: C# that calls it throws.</summary>
public partial struct MemberCopyValue
{
    public int V;

    [GpuOperatorMacro(typeof(MemberCopyValue), nameof(Add))]
    public static MemberCopyValue operator +(MemberCopyValue left, MemberCopyValue right) =>
        throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref MemberCopyValue result, MemberCopyValue left, MemberCopyValue right) =>
        result.V = left.V + right.V;

    // The result is out: its target need not be assigned
    [GpuOperatorMacro(typeof(MemberCopyValue), nameof(AddNew))]
    public static MemberCopyValue operator |(MemberCopyValue left, MemberCopyValue right) =>
        throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void AddNew(out MemberCopyValue result, MemberCopyValue left, MemberCopyValue right) =>
        result = new MemberCopyValue { V = left.V + right.V };
}

/// <summary>A counter whose method changes it: a call on a readonly variable changes a copy.</summary>
public partial struct MemberCopyCounter
{
    public int N;

    [GpuDeviceFunction]
    public void Bump() => N++;
}

/// <summary>A resource whose <c>Dispose</c> uses private state, statements of every kind and an operator macro.</summary>
public partial struct MemberCopyScope : IDisposable
{
    private int _total;
    private MemberCopyCounter _calls;
    public int[] Log;
    public int Slot;
    public int X;
    public MemberCopyCounter Shared;

    public MemberCopyScope(int[] log, int slot, int x)
    {
        this = default;
        Log = log;
        Slot = slot;
        X = x;
    }

    [GpuDeviceFunction]
    public void Raise() => X++;

    public void Dispose()
    {
        for (int i = 0; i < 2; i++)
        {
            _total += X;
        }

        while (_total > 100)
        {
            _total -= 100;
        }

        switch (X)
        {
            case 3:
                _calls.Bump();
                break;
            default:
                _calls.N += 10;
                break;
        }

        MemberCopyValue a = default;
        a.V = _total * 100 + _calls.N + Shared.N * 1000;
        MemberCopyValue c = default;
        c = a + a;
        Log[Slot] += c.V;
    }
}

/// <summary>A resource whose <c>Dispose</c> is a partial method and holds forms that only C# resolves.</summary>
public partial struct MemberCopyForms : IDisposable
{
    private int _x;
    private int _y;
    public int[] Log;

    public MemberCopyForms(int[] log, int x)
    {
        this = default;
        Log = log;
        _x = x;
    }

    [GpuDeviceFunction]
    private static int Twice(int value)
    {
        MemberCopyValue a = default;
        a.V = value;
        MemberCopyValue c = default;
        c = a + a;
        return c.V;
    }

    public partial void Dispose();

    public partial void Dispose()
    {
        // The names of tuple elements, a struct assigned field by field, nameof of a private member and a local function
        // declared after its use
        var t = (_x, _y);
        MemberCopyCounter counter;
        counter.N = t._x;
        counter.Bump();
        _y = counter.N + nameof(_x).Length;
        Log[0] = Twice(Plus(_y));
        static int Plus(int value) => value + 1;
    }
}

/// <summary>A ref struct resource, whose <c>Dispose</c> C# finds by its pattern.</summary>
public ref partial struct MemberCopyRefScope
{
    public Span<int> Log;
    public int X;

    [GpuDeviceFunction]
    public void Raise() => X++;

    public void Dispose()
    {
        MemberCopyValue a = default;
        a.V = X;
        MemberCopyValue c = default;
        c = a + a;
        Log[1] = c.V;
    }
}

/// <summary>A generic resource nested in a generic struct.</summary>
public static partial class MemberCopyOuter<T>
    where T : unmanaged
{
    /// <summary>The resource.</summary>
    public partial struct Scope : IDisposable
    {
        private T _unused;
        public int[] Log;
        public int Slot;

        void IDisposable.Dispose()
        {
            MemberCopyValue a = default;
            a.V = Slot + 5;
            MemberCopyValue c = default;
            c = a + a;
            Log[Slot] = c.V;
        }
    }
}

/// <summary>A key whose order comes from an operator macro.</summary>
public partial struct MemberCopyKey : IComparable<MemberCopyKey>
{
    public int V;

    public int CompareTo(MemberCopyKey other)
    {
        MemberCopyValue a = default;
        a.V = V;
        MemberCopyValue b = default;
        b.V = -other.V;
        MemberCopyValue c = default;
        c = a + b;
        return c.V;
    }
}

/// <summary>A comparer whose sign turns the order around.</summary>
public partial struct MemberCopyComparer : IComparer<MemberCopyKey>
{
    private int _sign;

    public MemberCopyComparer(int sign) => _sign = sign;

    public int Compare(MemberCopyKey x, MemberCopyKey y)
    {
        MemberCopyValue a = default;
        a.V = x.V * _sign;
        MemberCopyValue b = default;
        b.V = -y.V * _sign;
        MemberCopyValue c = default;
        c = a + b;
        return c.V;
    }
}

/// <summary>Properties whose accessors expand an operator macro, one through the other.</summary>
public partial struct MemberCopyProperties
{
    private int _raw;

    public int Doubled
    {
        get
        {
            MemberCopyValue a = default;
            a.V = _raw;
            MemberCopyValue c = default;
            c = a + a;
            return c.V;
        }
        private set
        {
            MemberCopyValue a = default;
            a.V = value;
            MemberCopyValue c = default;
            c = a + a;
            _raw = c.V;
        }
    }

    // Holds no macro itself
    private int Quadrupled => Doubled + this.Doubled;

    public partial int Last { get; }

    public partial int Last => Quadrupled + 1;

    [GpuDeviceFunction]
    public void Store(int value)
    {
        Doubled = value;
        Doubled += 1;
    }
}

/// <summary>A getter and a setter that expand an operator macro, the setter without a getter (#2292).</summary>
public partial struct MemberCopyHolder
{
    public int X;

    public int Twice
    {
        get
        {
            MemberCopyValue c;
            c = new MemberCopyValue { V = X } | new MemberCopyValue { V = X };
            return c.V;
        }
    }

    public int Bumped
    {
        set
        {
            MemberCopyValue c;
            c = new MemberCopyValue { V = value } | new MemberCopyValue { V = 7 };
            X = c.V;
        }
    }
}

/// <summary>
/// Struct members that C# runs itself (the <c>Dispose</c> of a <c>using</c>, the comparison of a <c>Sort</c>, a
/// property) and that expand an operator macro (#1073). <see cref="ManagedMemberCopyTests"/> checks the values on the
/// native target, <c>ManagedMemberCopyManagedTests</c> on the managed path.
/// </summary>
public static partial class ManagedMemberCopyKernels
{
    [GpuKernel]
    public static void UsingKernel(int[] result)
    {
        using (var statement = new MemberCopyScope(result, 0, 3))
        {
            result[1] = statement.X;
        }

        var source = new MemberCopyScope(result, 2, 60);
        using (source)
        {
            source.X = 7;
        }

        for (int i = 0; i < 3; i++)
        {
            using MemberCopyScope first = new(result, 3, i), second = new(result, 4, i + 1);
            if (i == 1)
            {
                continue;
            }

            result[5] += second.X;
        }
    }

    // A using variable is readonly: a call on its field changes a copy, a call on itself changes it
    [GpuKernel]
    public static void UsingVariableKernel(int[] result)
    {
        using (var scope = new MemberCopyScope(result, 0, 3))
        {
            scope.Shared.Bump();
            (scope).Shared.Bump();
            scope.Raise();
            result[1] = scope.X * 10 + scope.Shared.N;
            var copy = scope.Shared;
            copy.Bump();
            result[2] = copy.N;
        }
    }

    // The barrier suspends the thread, so the kernel runs as a state machine or on a stack
    [GpuKernel]
    public static void UsingBarrierKernel(int[] result)
    {
        {
            using var scope = new MemberCopyScope(result, ThreadIndex.X, 3);
        }

        Gpu.SyncThreads();
        result[2 + ThreadIndex.X] = result[1 - ThreadIndex.X] + ThreadIndex.X;
    }

    [GpuKernel]
    public static void DisposeFormKernel(int[] result)
    {
        using (new MemberCopyForms(result, 3))
        {
        }

        using (var scope = new MemberCopyRefScope { Log = result, X = 3 })
        {
            scope.Raise();
        }

        using var ints = new MemberCopyOuter<int>.Scope { Log = result, Slot = 2 };
        using var longs = new MemberCopyOuter<long>.Scope { Log = result, Slot = 3 };
    }

    [GpuKernel]
    public static void SortKernel(int[] result)
    {
        Span<MemberCopyKey> keys = stackalloc MemberCopyKey[5];
        Span<int> items = stackalloc int[5];
        for (int i = 0; i < 5; i++)
        {
            keys[i].V = (i * 3 + 1) % 5;
            items[i] = i;
        }

        keys.Sort(items);
        keys.Sort(new MemberCopyComparer(-1));
        result[0] = keys[0].V * 10000 + keys[1].V * 1000 + keys[2].V * 100 + keys[3].V * 10 + keys[4].V;
        result[1] = items[0] * 10000 + items[1] * 1000 + items[2] * 100 + items[3] * 10 + items[4];
        keys.Sort();
        result[2] = keys[0].V * 10000 + keys[1].V * 1000 + keys[2].V * 100 + keys[3].V * 10 + keys[4].V;
    }

    [GpuKernel]
    public static void PropertyKernel(int[] result)
    {
        MemberCopyProperties value = default;
        value.Store(3);
        result[0] = value.Doubled;
        result[1] = value.Last;
    }

    [GpuKernel]
    public static void GetterKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var holder = new MemberCopyHolder { X = 3 + t };
        result[t] = holder.Twice;
    }

    [GpuKernel]
    public static void LibraryUsingKernel(int[] result)
    {
        using var guard = new LibMacroGuard { Log = result, X = 10 };
    }

    // The scope of each using but the last holds a yield; the consumer of the values may stop before the end
    [GpuDeviceFunction]
    private static IEnumerable<int> YieldInUsing(int[] log, int count)
    {
        using var outer = new MemberCopyScope(log, 0, 3);
        for (int i = 0; i < count; i++)
        {
            using MemberCopyScope first = new(log, 1, i), second = new(log, 2, i + 1);
            if (i == 1)
            {
                continue;
            }

            yield return outer.X * 10 + second.X;
        }

        using (new MemberCopyScope(log, 3, 5))
            yield return 7;

        using (var statement = new MemberCopyScope(log, 3, 6))
        {
            yield return statement.X;
        }

        using (var refs = new MemberCopyRefScope { Log = log, X = 4 })
        {
            log[4] += refs.X;
        }

        using var library = new LibMacroGuard { Log = log, X = 10 };
        if (count > 2)
        {
            yield break;
        }

        yield return 9;
    }

    [GpuKernel]
    public static void IteratorUsingKernel(int[] result)
    {
        foreach (int value in YieldInUsing(result, 3))
        {
            result[5] = result[5] * 10 + value;
            result[6] += result[1];
        }
    }

    [GpuKernel]
    public static void IteratorUsingBreakKernel(int[] result)
    {
        foreach (int value in YieldInUsing(result, 3))
        {
            result[5] = value;
            break;
        }
    }

    [GpuKernel]
    public static void SetterKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var holder = new MemberCopyHolder();
        holder.Bumped = t;
        var initialized = new MemberCopyHolder { Bumped = 10 };
        result[t] = holder.X + initialized.X * 100;
    }
}
