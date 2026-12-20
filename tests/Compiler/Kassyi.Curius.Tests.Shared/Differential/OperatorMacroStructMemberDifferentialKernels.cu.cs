#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A value whose <c>+</c> is an operator macro: the managed path expands it, the operator body throws.</summary>
public partial struct DiffDisposeValue
{
    public int V;

    [GpuOperatorMacro(typeof(DiffDisposeValue), nameof(Add))]
    public static DiffDisposeValue operator +(DiffDisposeValue left, DiffDisposeValue right) =>
        throw new GpuOnlyException();

    [GpuDeviceFunction]
    public static void Add(ref DiffDisposeValue result, DiffDisposeValue left, DiffDisposeValue right)
    {
        result.V = left.V + right.V;
    }

    /// <summary>A device function that holds an operator macro, which <c>DiffDisposeCalleeGuard.Dispose</c> calls.</summary>
    [GpuDeviceFunction]
    public static int Twice(int v)
    {
        var a = new DiffDisposeValue { V = v };
        var c = new DiffDisposeValue();
        c = a + a;
        return c.V;
    }
}

/// <summary>
/// A struct whose <c>Dispose</c> holds an operator macro and logs <c>2 * X + Calls</c>, which a mutating call in
/// the <c>using</c> body changes (a using variable is not copied).
/// </summary>
public partial struct DiffDisposeGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;
    public int Calls;

    [GpuDeviceFunction]
    public void Bump() => Calls++;

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Calls;
    }
}

/// <summary>A <c>Dispose</c> that reads private members, which the holder class beside the struct reaches by stubs.</summary>
public struct DiffDisposePrivateGuard : IDisposable
{
    private int _x;
    private int _scale;
    private int Offset { get; set; }

    public int[] Log;
    public int Index;

    public DiffDisposePrivateGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        _x = x;
        _scale = 3;
        Offset = 4;
    }

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = _x * _scale };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Offset;
    }
}

/// <summary>A <c>Dispose</c> that calls a device function that holds an operator macro.</summary>
public struct DiffDisposeCalleeGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;

    public void Dispose()
    {
        Log[Index] = DiffDisposeValue.Twice(X);
    }
}

/// <summary>A <c>Dispose</c> that needs no copy: the managed path runs it as the user wrote it.</summary>
public struct DiffDisposePlainGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;

    public void Dispose()
    {
        Log[Index] = X + 1;
    }
}

/// <summary>A <c>Dispose</c> that is also a device function, which a <c>using</c> runs through the same copy.</summary>
public partial struct DiffDisposeAttributedGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;

    [GpuDeviceFunction]
    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V;
    }
}

/// <summary>An explicit interface implementation of <c>Dispose</c>, which the copy takes the same way.</summary>
public struct DiffDisposeExplicitGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;

    void IDisposable.Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V;
    }
}

#pragma warning disable CS8656 // The call of Bump on a copy of this is what the cases check
/// <summary>
/// A <c>readonly</c> <c>Dispose</c> that calls a member that changes the struct: C# runs that call on a copy of
/// <c>this</c>, so the log shows the value of <c>Calls</c> before the call.
/// </summary>
public partial struct DiffDisposeReadonlyGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;
    public int Calls;

    [GpuDeviceFunction]
    public void Bump() => Calls++;

    public readonly void Dispose()
    {
        Bump();
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Calls;
    }
}
#pragma warning restore CS8656

/// <summary>
/// A <c>Dispose</c> that holds an operator macro and folds <c>2 * X + Calls</c> into the log (<c>Log * 7 + ...</c>), so
/// that the value shows how many times and in which order the resources were disposed.
/// </summary>
public partial struct DiffDisposeTraceGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;
    public int Calls;

    [GpuDeviceFunction]
    public void Bump() => Calls++;

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = Log[Index] * 7 + c.V + Calls;
    }
}

/// <summary>A struct that a <c>Dispose</c> reads through a private auto-property; <c>Bump</c> changes the struct it runs on.</summary>
public partial struct DiffDisposeCounter
{
    public int N;

    [GpuDeviceFunction]
    public void Bump() => N++;

    /// <summary>Reads the argument after it has been passed by value, which a callee changes on its own copy.</summary>
    [GpuDeviceFunction]
    public static int BumpedCopy(DiffDisposeCounter counter)
    {
        counter.Bump();
        return counter.N;
    }
}

/// <summary>
/// A <c>Dispose</c> that calls a changing member on a private auto-property of a struct type: C# calls it on the copy
/// that the getter returns, so the property keeps its value.
/// </summary>
public partial struct DiffDisposePropertyCallGuard : IDisposable
{
    private DiffDisposeCounter Counter { get; set; }
    public int[] Log;
    public int Index;
    public int X;

    public DiffDisposePropertyCallGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        X = x;
        Counter = new DiffDisposeCounter { N = 1 };
    }

    public void Dispose()
    {
        Counter.Bump();
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Counter.N;
    }
}

/// <summary>The same with an <c>init</c> accessor: the getter is the same, so is the copy it returns.</summary>
public partial struct DiffDisposePropertyInitGuard : IDisposable
{
    private DiffDisposeCounter Counter { get; init; }
    public int[] Log;
    public int Index;
    public int X;

    public DiffDisposePropertyInitGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        X = x;
        Counter = new DiffDisposeCounter { N = 1 };
    }

    public void Dispose()
    {
        Counter.Bump();
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Counter.N;
    }
}

#pragma warning disable CS8656 // The call of Bump on a copy of this is what the case checks
/// <summary>The same in a <c>readonly</c> <c>Dispose</c>, which reads the property through a readonly <c>this</c>.</summary>
public partial struct DiffDisposePropertyReadonlyGuard : IDisposable
{
    private DiffDisposeCounter Counter { get; set; }
    public int[] Log;
    public int Index;
    public int X;

    public DiffDisposePropertyReadonlyGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        X = x;
        Counter = new DiffDisposeCounter { N = 1 };
    }

    public readonly void Dispose()
    {
        Counter.Bump();
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Counter.N;
    }
}
#pragma warning restore CS8656

#pragma warning disable CS8656 // The call of Bump on a copy is what the cases check

/// <summary>A <c>Dispose</c> that calls a changing member on a private field: the field is a variable, so the call changes it and the log sees it.</summary>
public partial struct DiffDisposeFieldMutableGuard : IDisposable
{
    private DiffDisposeCounter _counter;
    public int[] Log;
    public int Index;
    public int X;

    public DiffDisposeFieldMutableGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        X = x;
        _counter = new DiffDisposeCounter { N = 1 };
    }

    public void Dispose()
    {
        _counter.Bump();
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + _counter.N;
    }
}

/// <summary>The same with a <c>readonly</c> field, which C# copies for the call.</summary>
public partial struct DiffDisposeFieldReadonlyGuard : IDisposable
{
    private readonly DiffDisposeCounter _counter;
    public int[] Log;
    public int Index;
    public int X;

    public DiffDisposeFieldReadonlyGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        X = x;
        _counter = new DiffDisposeCounter { N = 1 };
    }

    public void Dispose()
    {
        _counter.Bump();
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + _counter.N;
    }
}

/// <summary>The same in a <c>readonly</c> <c>Dispose</c>, where the field is readonly as well.</summary>
public partial struct DiffDisposeFieldReadonlyDisposeGuard : IDisposable
{
    private DiffDisposeCounter _counter;
    public int[] Log;
    public int Index;
    public int X;

    public DiffDisposeFieldReadonlyDisposeGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        X = x;
        _counter = new DiffDisposeCounter { N = 1 };
    }

    public readonly void Dispose()
    {
        _counter.Bump();
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + _counter.N;
    }
}
#pragma warning restore CS8656

/// <summary>
/// A <c>Dispose</c> that passes a private auto-property to an <c>in</c> parameter: C# passes a copy of the value, so a write to
/// the property while the callee runs is not seen through the parameter.
/// </summary>
public partial struct DiffDisposePropertyInGuard : IDisposable
{
    private DiffDisposeCounter Counter { get; set; }
    public int[] Log;
    public int Index;
    public int X;

    public DiffDisposePropertyInGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        X = x;
        Counter = new DiffDisposeCounter { N = 1 };
    }

    [GpuDeviceFunction]
    public int ReadWhileOverwriting(in DiffDisposeCounter snapshot)
    {
        Counter = new DiffDisposeCounter { N = 100 };
        return snapshot.N;
    }

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + ReadWhileOverwriting(Counter);
    }
}

/// <summary>A <c>Dispose</c> that passes a private auto-property by value, to a method that changes its parameter.</summary>
public partial struct DiffDisposePropertyByValueGuard : IDisposable
{
    private DiffDisposeCounter Counter { get; set; }
    public int[] Log;
    public int Index;
    public int X;

    public DiffDisposePropertyByValueGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        X = x;
        Counter = new DiffDisposeCounter { N = 1 };
    }

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + DiffDisposeCounter.BumpedCopy(Counter) * 10 + Counter.N;
    }
}

/// <summary>
/// A <c>Dispose</c> that writes private auto-properties by assignment, compound assignment and increment: a write
/// goes to the property itself, and a later read sees it.
/// </summary>
public partial struct DiffDisposePropertyWriteGuard : IDisposable
{
    private DiffDisposeCounter Counter { get; set; }
    private int Tally { get; set; }
    public int[] Log;
    public int Index;
    public int X;

    public DiffDisposePropertyWriteGuard(int[] log, int index, int x)
    {
        Log = log;
        Index = index;
        X = x;
        Counter = new DiffDisposeCounter { N = 1 };
        Tally = 10;
    }

    public void Dispose()
    {
        Tally++;
        Tally += 2;
        Counter = new DiffDisposeCounter { N = 7 };
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Tally + Counter.N;
    }
}

/// <summary>
/// A <c>Dispose</c> whose operator macro writes its result into a private auto-property of another variable of the
/// struct: the macro passes the storage of the property by reference, which C# has no spelling for.
/// </summary>
public partial struct DiffDisposePropertyTargetGuard : IDisposable
{
    private DiffDisposeValue Sum { get; set; }
    public int[] Log;
    public int Index;
    public int X;

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        DiffDisposePropertyTargetGuard other = default;
        other.Sum = a + a;
        Log[Index] = other.Sum.V + 1;
    }
}

/// <summary>A <c>Dispose</c> that assigns private auto-properties by deconstruction: each element is a store into its property.</summary>
public partial struct DiffDisposePropertyDeconstructGuard : IDisposable
{
    private int Tally { get; set; }
    private int Other { get; set; }
    public int[] Log;
    public int Index;
    public int X;

    public void Dispose()
    {
        (Tally, Other) = (5, 7);
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Tally * 10 + Other;
    }
}

/// <summary>A <c>Dispose</c> that assigns a private auto-property of a nullable type with <c>??=</c>.</summary>
public partial struct DiffDisposePropertyCoalesceGuard : IDisposable
{
    private int? Maybe { get; set; }
    public int[] Log;
    public int Index;
    public int X;

    public void Dispose()
    {
        Maybe ??= 4;
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + Maybe.GetValueOrDefault();
    }
}

/// <summary>A <c>Dispose</c> whose operator macro writes its result into a private auto-property of the struct itself (an implicit <c>this</c>).</summary>
public partial struct DiffDisposePropertyImplicitTargetGuard : IDisposable
{
    private DiffDisposeValue Sum { get; set; }
    public int[] Log;
    public int Index;
    public int X;

    public void Dispose()
    {
        var a = new DiffDisposeValue { V = X };
        Sum = a + a;
        Log[Index] = Sum.V + 1;
    }
}

/// <summary>A <c>Dispose</c> that writes private fields by deconstruction, compound assignment and increment.</summary>
public partial struct DiffDisposeFieldWritesGuard : IDisposable
{
    private int _first;
    private int _second;
    public int[] Log;
    public int Index;
    public int X;

    public void Dispose()
    {
        (_first, _second) = (5, 7);
        _first += 1;
        _second++;
        var a = new DiffDisposeValue { V = X };
        var c = new DiffDisposeValue();
        c = a + a;
        Log[Index] = c.V + _first * 10 + _second;
    }
}

/// <summary>
/// A <c>Dispose</c> that holds an operator macro, called by <c>using</c> in every form: the managed path calls a copy
/// of it that Curius writes beside the struct, on the variable that C# disposes.
/// </summary>
[SkipSnapshotConsistency("Verified by OperatorMacroStructMemberDifferentialTests, which compares every path with a reference")]
public static partial class OperatorMacroStructMemberDifferentialKernels
{
    public static readonly string[] LoggedColumns = ["logged_by_dispose"];

    private struct DiffDisposeNestedGuard : IDisposable
    {
        public int[] Log;
        public int Index;
        public int X;

        public void Dispose()
        {
            var a = new DiffDisposeValue { V = X };
            var c = new DiffDisposeValue();
            c = a + a;
            Log[Index] = c.V;
        }
    }

    [GpuKernel]
    public static void DisposeUsingDeclaration(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        r[tid] = -1;
        {
            using var g = new DiffDisposeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
            g.Bump();
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeUsingStatement(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using (var g = new DiffDisposeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 })
        {
            r[tid] = -7;
            g.Bump();
        }
    }

    // C# disposes a copy of the variable that using (g) names, made before the body: the call in the body is not seen
    [GpuKernel]
    public static void DisposeUsingExpression(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        var g = new DiffDisposeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
        using (g)
        {
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeReadonlyUsingDeclaration(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        {
            using var g = new DiffDisposeReadonlyGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeReadonlyUsingStatement(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using (var g = new DiffDisposeReadonlyGuard { Log = r, Index = tid, X = inputs[tid] % 1000 })
        {
            g.Bump();
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeReadonlyUsingExpression(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        var g = new DiffDisposeReadonlyGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
        using (g)
        {
            g.Bump();
        }
    }

    [GpuKernel]
    public static void DisposeDeviceFunctionMember(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeAttributedGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposePrivateMembers(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePrivateGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposeThroughDeviceFunction(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        Release(r, tid, inputs[tid] % 1000);
    }

    [GpuDeviceFunction]
    private static void Release(int[] log, int index, int x)
    {
        using var g = new DiffDisposeGuard { Log = log, Index = index, X = x };
        g.Bump();
    }

    [GpuKernel]
    public static void DisposeCallsMacroFunction(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeCalleeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposeExplicitImplementation(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeExplicitGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposeNestedPrivateStruct(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeNestedGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposeWithoutMacro(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePlainGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    // Two resources of one declaration are disposed in the reverse order: the second logs 10000, the first logs 2 * x
    // last
    [GpuKernel]
    public static void DisposeTwoResources(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using DiffDisposeGuard first = new DiffDisposeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 },
            second = new DiffDisposeGuard { Log = r, Index = tid, X = 5000 };
    }

    // The using body returns on the even inputs: the finally still runs, and the statement after the using does not
    [GpuKernel]
    public static void DisposeReturnsFromBody(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        int x = inputs[tid] % 1000;
        r[tid] = 0;
        using (var g = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x })
        {
            g.Bump();
            if (x % 2 == 0)
            {
                return;
            }

            g.Bump();
        }

        r[tid] += 100000;
    }

    // Each iteration disposes its own resource; the body breaks out of the loop in the third one
    [GpuKernel]
    public static void DisposeBreaksOutOfLoop(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        int x = inputs[tid] % 1000;
        r[tid] = 0;
        for (int i = 0; i < 5; i++)
        {
            using (var g = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x + i })
            {
                g.Bump();
                if (i == 2)
                {
                    break;
                }
            }
        }
    }

    // The odd iterations continue before they bump: the finally runs on every path of the body
    [GpuKernel]
    public static void DisposeContinuesTheLoop(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        int x = inputs[tid] % 1000;
        r[tid] = 0;
        for (int i = 0; i < 4; i++)
        {
            using var g = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x + i };
            if (i % 2 == 1)
            {
                continue;
            }

            g.Bump();
        }
    }

    // The inner resource is disposed before the outer one
    [GpuKernel]
    public static void DisposeNestedUsings(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        int x = inputs[tid] % 1000;
        r[tid] = 0;
        using (var outer = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x })
        {
            outer.Bump();
            using (var inner = new DiffDisposeTraceGuard { Log = r, Index = tid, X = x + 1 })
            {
                inner.Bump();
                inner.Bump();
            }
        }
    }

    [GpuKernel]
    public static void DisposePropertyCall(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyCallGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposePropertyInit(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyInitGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposePropertyReadonly(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyReadonlyGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposePropertyIn(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyInGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposePropertyByValue(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyByValueGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposePropertyWrite(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyWriteGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposePropertyTarget(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyTargetGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposeFieldMutable(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeFieldMutableGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposeFieldReadonly(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeFieldReadonlyGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposeFieldReadonlyDispose(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeFieldReadonlyDisposeGuard(r, tid, inputs[tid] % 1000);
    }

    [GpuKernel]
    public static void DisposePropertyDeconstruct(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyDeconstructGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposePropertyCoalesce(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyCoalesceGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposePropertyImplicitTarget(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposePropertyImplicitTargetGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }

    [GpuKernel]
    public static void DisposeFieldWrites(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        using var g = new DiffDisposeFieldWritesGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
    }
}
