// ReSharper disable All
using System;
using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;
using Kassyi.Curius.Tests.DeviceLibrary;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>A value whose operator exists only as a macro: C# that calls it throws.</summary>
public partial struct MemberStopValue
{
    public int V;

    [GpuOperatorMacro(typeof(MemberStopValue), nameof(Add))]
    public static MemberStopValue operator +(MemberStopValue left, MemberStopValue right) =>
        throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref MemberStopValue result, MemberStopValue left, MemberStopValue right) =>
        result.V = left.V + right.V;
}

/// <summary>A ref struct resource whose <c>Dispose</c> expands an operator macro.</summary>
public ref partial struct MemberStopScope
{
    public Span<int> Log;
    public int X;

    [GpuDeviceFunction]
    public void Raise() => X++;

    public void Dispose()
    {
        MemberStopValue a = default;
        a.V = X;
        MemberStopValue c = default;
        c = a + a;
        Log[1] = c.V;
    }
}

/// <summary>A resource whose <c>Dispose</c> expands an operator macro and adds twice its value to its slot.</summary>
public partial struct MemberStopResource : IDisposable
{
    public int[] Log;
    public int Slot;
    public int X;

    public void Dispose()
    {
        MemberStopValue c = default;
        c = new MemberStopValue { V = X } + new MemberStopValue { V = X };
        Log[Slot] += c.V;
    }
}

/// <summary>A struct whose constructor expands an operator macro, which no copy can replace.</summary>
public partial struct MemberStopBox
{
    public int V;

    public MemberStopBox(int value)
    {
        MemberStopValue c = default;
        c = new MemberStopValue { V = value } + new MemberStopValue { V = value };
        V = c.V;
    }

    [GpuDeviceFunction]
    public static int Box(int value) => new MemberStopBox(value).V;
}

/// <summary>A property that has a copy, and reaches the constructor only through a device function.</summary>
public partial struct MemberStopHolder
{
    public int X;

    public int Boxed => MemberStopBox.Box(X);
}

/// <summary>A value whose operator macro has a target that runs the constructor.</summary>
public partial struct MemberStopTarget
{
    public int V;

    [GpuOperatorMacro(typeof(MemberStopTarget), nameof(Add))]
    public static MemberStopTarget operator +(MemberStopTarget left, MemberStopTarget right) =>
        throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref MemberStopTarget result, MemberStopTarget left, MemberStopTarget right) =>
        result.V = new MemberStopBox(left.V).V + right.V;
}

/// <summary>A copied <c>Dispose</c> whose operator macro has a target that runs the constructor.</summary>
public partial struct MemberStopTargetScope : IDisposable
{
    public int[] Log;

    public void Dispose()
    {
        MemberStopTarget c = default;
        c = new MemberStopTarget { V = 3 } + default(MemberStopTarget);
        Log[0] = c.V;
    }
}

/// <summary>
/// A generic struct whose members dispose a value of the type argument: only the code that constructs it knows whose
/// <c>Dispose</c> runs.
/// </summary>
public partial struct MemberStopGeneric<T> : IDisposable
    where T : struct, IDisposable
{
    public T Inner;
    public int V;

    public MemberStopGeneric(T inner)
    {
        Inner = inner;
        using (inner)
        {
            V = 1;
        }
    }

    public int Value
    {
        get
        {
            using (Inner)
            {
                return 1;
            }
        }
    }

    public void Dispose()
    {
        using (Inner)
        {
        }
    }
}

/// <summary>A key whose comparison counts itself in the key: <c>Sort</c> must run it on the elements.</summary>
public partial struct MemberCountingKey : IComparable<MemberCountingKey>
{
    public int V;
    public int Count;

    public int CompareTo(MemberCountingKey other)
    {
        Count++;
        MemberStopValue c = default;
        c = new MemberStopValue { V = V } + new MemberStopValue { V = -other.V };
        return c.V;
    }
}

/// <summary>A property that gives a reference to a field of the struct itself.</summary>
public partial struct MemberUnscopedHolder
{
    private int _value;
#pragma warning disable CS0436 // The compiler assemblies also define UnscopedRefAttribute; the source definition wins
    [UnscopedRef]
    public ref int Value
    {
        get
        {
            MemberStopValue c = default;
            c = new MemberStopValue { V = _value } + new MemberStopValue { V = 1 };
            _value = c.V;
            return ref _value;
        }
    }

    public ref int Other
    {
        [UnscopedRef]
        get
        {
            MemberStopValue c = default;
            c = new MemberStopValue { V = _value } + new MemberStopValue { V = 2 };
            _value = c.V;
            return ref _value;
        }
    }
}
#pragma warning restore CS0436
/// <summary>
/// Kernels that run a struct member without a managed copy, directly or through other code: the managed path and plain
/// C# must refuse them, because the operator of a macro may compute another value there (#1073). From
/// <see cref="CountingSortKernel"/> on, the kernels run forms whose copy must behave as the member does.
/// </summary>
public static partial class ManagedMemberStopKernels
{
    [GpuKernel]
    public static void ConstructorKernel(int[] result) => result[ThreadIndex.X] = new MemberStopBox(3).V;

    [GpuKernel]
    public static void ConstructorBarrierKernel(int[] result)
    {
        var box = new MemberStopBox(3);
        Gpu.SyncThreads();
        result[ThreadIndex.X] = box.V;
    }

    [GpuKernel]
    public static void ThroughCopyKernel(int[] result) =>
        result[ThreadIndex.X] = new MemberStopHolder { X = 3 }.Boxed;

    [GpuKernel]
    public static void ThroughFunctionKernel(int[] result) => result[ThreadIndex.X] = MemberStopBox.Box(3);

    [GpuKernel]
    public static void LibraryMemberKernel(int[] result) => result[ThreadIndex.X] = new LibMacroBox(3).V;

    [GpuKernel]
    public static void LibraryFunctionKernel(int[] result) => result[ThreadIndex.X] = LibMacroBox.Box(3);

    [GpuKernel]
    public static void MacroTargetKernel(int[] result)
    {
        MemberStopTarget c = default;
        c = new MemberStopTarget { V = 3 } + default(MemberStopTarget);
        result[0] = c.V;
    }

    [GpuKernel]
    public static void MacroTargetInCopyKernel(int[] result)
    {
        using var scope = new MemberStopTargetScope { Log = result };
    }

    // Each of these four disposes a resource of the value 3 through the type argument; the empty using makes its
    // Dispose part of the native code
    [GpuKernel]
    public static void GenericConstructorKernel(int[] result)
    {
        using (new MemberStopResource { Log = result })
        {
        }

        var made = new MemberStopGeneric<MemberStopResource>(new MemberStopResource { Log = result, X = 3 });
    }

    [GpuKernel]
    public static void GenericPropertyKernel(int[] result)
    {
        using (new MemberStopResource { Log = result })
        {
        }

        MemberStopGeneric<MemberStopResource> value = default;
        value.Inner = new MemberStopResource { Log = result, X = 3 };
        int one = value.Value;
    }

    [GpuKernel]
    public static void GenericDisposeKernel(int[] result)
    {
        using (new MemberStopResource { Log = result })
        {
        }

        MemberStopGeneric<MemberStopResource> value = default;
        value.Inner = new MemberStopResource { Log = result, X = 3 };
        using (value)
        {
        }
    }

    // The type argument is itself a generic struct, whose Dispose reaches the macro
    [GpuKernel]
    public static void GenericNestedKernel(int[] result)
    {
        using (new MemberStopResource { Log = result })
        {
        }

        MemberStopGeneric<MemberStopGeneric<MemberStopResource>> value = default;
        value.Inner.Inner = new MemberStopResource { Log = result, X = 3 };
        using (value)
        {
        }
    }

    // <c>values</c> holds the keys; the counts of the sorted keys go to <c>counts</c>
    [GpuKernel]
    public static void CountingSortKernel(int[] values, int[] counts)
    {
        Span<MemberCountingKey> keys = stackalloc MemberCountingKey[40];
        for (int i = 0; i < 40; i++)
        {
            keys[i] = new MemberCountingKey { V = values[i] };
        }

        keys.Sort();
        for (int i = 0; i < 40; i++)
        {
            values[i] = keys[i].V;
            counts[i] = keys[i].Count;
        }
    }

    [GpuKernel]
    public static void ScopedUsingKernel(int[] result)
    {
        using scoped var scope = new MemberStopScope { Log = result, X = 3 };
        scope.Raise();
    }

    [GpuKernel]
    public static void UnscopedPropertyKernel(int[] result)
    {
        MemberUnscopedHolder holder = default;
        holder.Value += 10;
        result[0] = holder.Value;
        holder.Other += 10;
        result[1] = holder.Other;
    }

    // The copy leaves the regions out and keeps each pragma once, before the variable whose value it precedes
    [GpuKernel]
    public static void DirectiveUsingKernel(int[] result)
    {
        using MemberStopResource first
#region Two resources
#pragma warning disable CS0612
            = new MemberStopResource { Log = result, Slot = 0, X = 3 },
            second
#pragma warning restore CS0612
                = new MemberStopResource { Log = result, Slot = 1, X = 4 };
#endregion
        using MemberStopScope third
#region A ref struct
#pragma warning disable CS0618
            = new MemberStopScope { Log = result, X = 5 };
#endregion
        result[1] = 0;
    }

    // The property runs the constructor of its type argument, which gives 6
    [GpuKernel]
    public static void GenericNewKernel(int[] result) => result[0] = default(MemberStopMaker<MemberStopFresh>).Made.V;
}

/// <summary>A struct whose parameterless constructor expands an operator macro.</summary>
public partial struct MemberStopFresh
{
    public int V;

    public MemberStopFresh()
    {
        MemberStopValue c = default;
        c = new MemberStopValue { V = 3 } + new MemberStopValue { V = 3 };
        V = c.V;
    }
}

/// <summary>A generic struct that creates its type argument.</summary>
public partial struct MemberStopMaker<T>
    where T : struct
{
    public T Made => new T();
}
