#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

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
public struct DiffDisposeGuard : IDisposable
{
    public int[] Log;
    public int Index;
    public int X;
    public int Calls;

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

/// <summary>
/// A <c>Dispose</c> that holds an operator macro, called by <c>using</c> in every form: the managed path calls a copy
/// of it that G# writes beside the struct, on the variable that C# disposes (#1073).
/// </summary>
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
    public static void DisposeExplicitCall(int[] inputs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= inputs.Length)
        {
            return;
        }

        var g = new DiffDisposeGuard { Log = r, Index = tid, X = inputs[tid] % 1000 };
        g.Bump();
        g.Dispose();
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
}
