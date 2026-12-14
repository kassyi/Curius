// ReSharper disable All
using System;
using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>The context of <see cref="RouteValue"/>'s operator macro, which counts its calls.</summary>
public struct RouteCtx
{
    public int Calls;
}

public struct RouteValue
{
    public int Value;

    public RouteValue(int value) => Value = value;

    [GpuOperatorMacro(typeof(RouteOps), nameof(RouteOps.Add))]
    public static RouteValue operator +(RouteValue left, RouteValue right) => throw new GpuOnlyException();
}

public static partial class RouteOps
{
    [GpuDeviceFunction]
    public static void Add(ref RouteCtx ctx, ref RouteValue result, RouteValue left, RouteValue right)
    {
        result.Value = left.Value + right.Value;
        ctx.Calls = ctx.Calls + 1;
    }
}

public static partial class RouteExtensions
{
    // An extension method that expands the operator macro, called in its reduced form
    [GpuDeviceFunction]
    public static int AddInto(this ref RouteCtx ctx, int a, int b)
    {
        RouteValue x = new RouteValue(a);
        RouteValue y = new RouteValue(b);
        RouteValue z = new RouteValue(0);
        z = x + y;
        return z.Value;
    }
}

// Internal so GeneratorSnapshotTests (which compiles this file in a second assembly referencing the test assembly)
// does not see two public extension methods on int[] (#940)
internal static partial class RouteGroupExtensions
{
    [GpuDeviceFunction]
    public static int AddElement(this int[] x, int a)
    {
        RouteCtx ctx = default;
        RouteValue vx = new RouteValue(x[0]);
        RouteValue vy = new RouteValue(a);
        RouteValue vz = new RouteValue(0);
        vz = vx + vy;
        // 1 when the operator macro passed this ctx to RouteOps.Add; 0 fails the test
        return vz.Value * ctx.Calls;
    }
}

/// <summary>
/// Device functions that expand an operator macro directly or through a call, and the forms that call them: on the
/// managed fallback each one runs from its managed version (#711). <see cref="OperatorMacroRoutingTests"/> checks the
/// values on the native target, <c>OperatorMacroRoutingManagedTests</c> on the managed fallback.
/// </summary>
public static partial class OperatorMacroRoutingKernels
{
    // Expands the operator macro
    [GpuDeviceFunction]
    public static int AddValues(ref RouteCtx ctx, int a, int b)
    {
        RouteValue x = new RouteValue(a);
        RouteValue y = new RouteValue(b);
        RouteValue z = new RouteValue(0);
        z = x + y;
        return z.Value;
    }

    // Expands none itself, but calls AddValues
    [GpuDeviceFunction]
    public static int AddThroughCall(ref RouteCtx ctx, int a, int b) => AddValues(ref ctx, a, b) * 10;

    // Reaches no operator macro: stays the user's method
    [GpuDeviceFunction]
    public static int Twice(int a) => a * 2;

    [GpuKernel]
    public static void TransitiveKernel(int[] values, int[] result)
    {
        RouteCtx ctx = default;
        result[0] = AddThroughCall(ref ctx, values[0], values[1]);
        result[1] = Twice(values[2]);
        result[2] = ctx.Calls;
    }

    // Recursive: the managed version calls itself
    [GpuDeviceFunction]
    public static int SumTo(ref RouteCtx ctx, int n)
    {
        if (n <= 0)
        {
            return 0;
        }

        RouteValue x = new RouteValue(n);
        RouteValue y = new RouteValue(SumTo(ref ctx, n - 1));
        RouteValue z = new RouteValue(0);
        z = x + y;
        return z.Value;
    }

    // The recursion of SumTo spills on purpose
#pragma warning disable CURI5001
    [GpuKernel]
    public static void RecursionKernel(int[] result)
    {
        RouteCtx ctx = default;
        result[0] = SumTo(ref ctx, 4);
        result[1] = ctx.Calls;
    }
#pragma warning restore CURI5001

    [GpuKernel]
    public static void ExtensionKernel(int[] values, int[] result)
    {
        RouteCtx ctx = default;
        result[0] = ctx.AddInto(values[0], values[1]);
        result[1] = ctx.Calls;
    }

    // Expands the operator macro with a context of its own
    [GpuDeviceFunction]
    public static int AddOne(int value)
    {
#pragma warning disable CS0219 // ctx is consumed by [GpuOperatorMacro("ctx.AddInto({0}, {1})")] during transpilation
        RouteCtx ctx = default;
#pragma warning restore CS0219
        RouteValue x = new RouteValue(value);
        RouteValue y = new RouteValue(1);
        RouteValue z = new RouteValue(0);
        z = x + y;
        return z.Value;
    }

    // The call is inside a StackLinq lambda
    [GpuKernel]
    public static void LambdaKernel(int[] values, int[] result)
    {
        result[0] = values.AsStackEnumerable().Select(v => AddOne(v)).Sum();
    }

    // A reduced extension method group passed to StackLinq and stored in a delegate before reassigning its receiver (#940)
    [GpuKernel]
    public static void ExtensionMethodGroupKernel(int[] values, int[] ten, int[] ninetyNine, int[] result)
    {
        int[] x = ten;
        result[0] = values.AsStackEnumerable().Select(x.AddElement).Sum();

        Func<int, int> addTen = x.AddElement;
        x = ninetyNine;
        result[1] = values.AsStackEnumerable().Select(addTen).Sum();
    }
}

// A kernel class nested in a partial outer class (#941)
public static partial class RouteOuter
{
    public static partial class NestedRoutingKernels
    {
        [GpuDeviceFunction]
        public static int AddNested(ref RouteCtx ctx, int a, int b)
        {
            RouteValue x = new RouteValue(a);
            RouteValue y = new RouteValue(b);
            RouteValue z = new RouteValue(0);
            z = x + y;
            return z.Value;
        }

        [GpuKernel]
        public static void NestedKernel(int[] values, int[] result)
        {
            RouteCtx ctx = default;
            result[0] = AddNested(ref ctx, values[0], values[1]);
            result[1] = ctx.Calls;
        }
    }
}
