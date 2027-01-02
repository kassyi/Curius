#nullable enable
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>Where a setter that keeps the address of its struct is called.</summary>
public enum StackallocAssignmentForm
{
    /// <summary><c>int* q = stackalloc int[] { s.P = 5 }</c>.</summary>
    Pointer,

    /// <summary><c>Span&lt;int&gt; q = stackalloc int[] { s.P = 5 }</c>.</summary>
    Span,

    /// <summary>The field is the index of an assignment target.</summary>
    IndexOfTarget,

    /// <summary>The assignment is the value of another one.</summary>
    Nested,

    /// <summary>A member of an object initializer, which belongs to the new object.</summary>
    ObjectInitializer
}

/// <summary>A struct whose setter keeps the address of a field of the struct.</summary>
public unsafe struct SelfReference
{
    public int F;
    public int* Me;

    public int P
    {
        set
        {
            fixed (int* p = &F)
            {
                Me = p;
            }

            F = value;
        }
    }
}

/// <summary>Kernels that give a variable a second name in the initializer of a stackalloc.</summary>
/// <remarks>One kernel per form: a second name that one form gives a variable holds for its whole kernel.</remarks>
public static unsafe partial class StackallocAssignmentOrderKernels
{
    [GpuDeviceFunction]
    private static int Two(int a, int b) => a * 1000 + b;

    [GpuDeviceFunction]
    private static int WriteThrough(int* p, int value)
    {
        *p = value;
        return 1;
    }

    /// <summary>A pointer local.</summary>
    [GpuKernel]
    public static void StackallocPointerKernel(int[] o)
    {
        SelfReference s = default;
        int* q = stackalloc int[] { s.P = 5 };
        o[0] = Two(s.F, WriteThrough(s.Me, 9)) + q[0];
    }

    /// <summary>A span local.</summary>
    [GpuKernel]
    public static void StackallocSpanKernel(int[] o)
    {
        SelfReference s = default;
        Span<int> q = stackalloc int[] { s.P = 5 };
        o[0] = Two(s.F, WriteThrough(s.Me, 9)) + q[0];
    }

    /// <summary>The field is the index of an assignment target.</summary>
    [GpuKernel]
    public static void StackallocIndexOfTargetKernel(int[] o)
    {
        SelfReference s = default;
        int* q = stackalloc int[] { s.P = 0 };
        o[s.F] = WriteThrough(s.Me, 1) + q[0];
    }

    /// <summary>The assignment is the value of another one.</summary>
    [GpuKernel]
    public static void StackallocNestedKernel(int[] o)
    {
        SelfReference s = default;
        int x = 0;
        int* q = stackalloc int[] { x = s.P = 5 };
        o[0] = Two(s.F, WriteThrough(s.Me, 9)) + q[0] + x;
    }

    /// <summary>A member of an object initializer, which belongs to the new object.</summary>
    [GpuKernel]
    public static void ObjectInitializerMemberKernel(int[] o)
    {
        SelfReference s = default;
        int y = 9;
        s.F = 5;
        s.Me = &y;
        SelfReference other = new SelfReference { P = 2 };
        o[0] = Two(s.F, WriteThrough(s.Me, 9)) + other.F;
    }
}
