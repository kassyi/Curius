#nullable enable
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Tests.Shared.Syntax;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>Which <c>Dispose</c> a <c>using</c> of a <c>ref struct</c> calls.</summary>
public enum UsingDisposePatternForm
{
    /// <summary>A default value, in a using statement with a variable.</summary>
    DefaultValue,

    /// <summary>A default value, in a using statement of an expression.</summary>
    DefaultValueOfExpression,

    /// <summary>A default value, in a using declaration.</summary>
    DefaultValueOfDeclaration,

    /// <summary>A body that assigns its parameter and returns early.</summary>
    AssignedParameter,

    /// <summary>An in parameter, and a double that is not a number.</summary>
    InParameter,

    /// <summary>A default value is preferred to an empty params array.</summary>
    DefaultValueBesideParams,

    /// <summary>Two methods with default values are ambiguous, so the interface is called.</summary>
    Ambiguous,

    /// <summary>A private method is not the pattern, so the interface is called.</summary>
    PrivateMethod,

    /// <summary>A method with a result is not the pattern, so the interface is called.</summary>
    MethodWithResult,

    /// <summary>A method without parameters that has a result hides one with a default value.</summary>
    ResultBeforeDefaultValue,

    /// <summary>A body that C# cannot run as written, so the managed path calls a copy of it.</summary>
    OperatorMacroBody
}

/// <summary>A Dispose with a default value beside the interface.</summary>
public unsafe ref struct DefaultValueResource : IDisposable
{
    public int* P;

    public void Dispose(int k = 3) => P[0] = k;

    void IDisposable.Dispose() => P[0] = 7;
}

/// <summary>A Dispose that assigns its parameter.</summary>
public unsafe ref struct AssignedParameterResource : IDisposable
{
    public int* P;

    public void Dispose(int k = 3, long scale = long.MinValue)
    {
        k += scale < 0 ? 10 : 20;
        if (k == 13)
        {
            P[0] = k;
            return;
        }

        P[0] = 1;
    }

    void IDisposable.Dispose() => P[0] = 7;
}

/// <summary>A Dispose with an in parameter.</summary>
public unsafe ref struct InParameterResource : IDisposable
{
    public int* P;

    public void Dispose(in int k = 4, double d = double.NaN) => P[0] = d != d ? k : 1;

    void IDisposable.Dispose() => P[0] = 7;
}

/// <summary>A Dispose with a default value beside one with a params array.</summary>
public unsafe ref struct BesideParamsResource : IDisposable
{
    public int* P;

    public void Dispose(int k = 3) => P[0] = k;

    public void Dispose(params int[] values) => P[0] = 1;

    void IDisposable.Dispose() => P[0] = 7;
}

/// <summary>Two Dispose methods with default values.</summary>
public unsafe ref struct AmbiguousResource : IDisposable
{
    public int* P;

    public void Dispose(int k = 3) => P[0] = k;

    public void Dispose(long k = 4) => P[0] = (int)k;

    void IDisposable.Dispose() => P[0] = 7;
}

/// <summary>A private Dispose with a default value.</summary>
public unsafe ref struct PrivateMethodResource : IDisposable
{
    public int* P;

    private void Dispose(int k = 3) => P[0] = k;

    void IDisposable.Dispose() => P[0] = 7;
}

/// <summary>A Dispose with a default value and a result.</summary>
public unsafe ref struct MethodWithResultResource : IDisposable
{
    public int* P;

    public int Dispose(int k = 3) => P[0] = k;

    void IDisposable.Dispose() => P[0] = 7;
}

/// <summary>A Dispose without parameters that has a result, beside one with a default value.</summary>
public unsafe ref struct ResultBeforeDefaultValueResource : IDisposable
{
    public int* P;

    public int Dispose() => P[0] = 1;

    public void Dispose(int k = 3) => P[0] = k;

    void IDisposable.Dispose() => P[0] = 7;
}

/// <summary>A Dispose with a default value whose body uses an operator macro.</summary>
public unsafe ref partial struct OperatorMacroBodyResource : IDisposable
{
    public int* P;

    public void Dispose(int k = 3)
    {
        MemberCopyValue a = default;
        a.V = k;
        MemberCopyValue c = default;
        c = a + a;
        P[0] = c.V;
    }

    void IDisposable.Dispose() => P[0] = 7;
}

/// <summary>Kernels whose using disposes a ref struct with more than one Dispose.</summary>
public static unsafe partial class UsingDisposePatternKernels
{
    /// <summary>The element that Dispose writes.</summary>
    [GpuDeviceFunction]
    private static int* Start(int[] o)
    {
        fixed (int* p = &o[0])
        {
            return p;
        }
    }

    /// <summary>Writes what the Dispose of the form writes.</summary>
    [GpuKernel]
    public static void DisposePatternKernel(int[] o, int form)
    {
        int* p = Start(o);
        switch (form)
        {
            case (int)UsingDisposePatternForm.DefaultValue:
                using (DefaultValueResource r = new DefaultValueResource { P = p })
                {
                    o[1] = 1;
                }

                break;
            case (int)UsingDisposePatternForm.DefaultValueOfExpression:
            {
                DefaultValueResource r = default;
                r.P = p;
                using (r)
                {
                    o[1] = 1;
                }

                break;
            }

            case (int)UsingDisposePatternForm.DefaultValueOfDeclaration:
            {
                using DefaultValueResource r = new DefaultValueResource { P = p };
                o[1] = 1;
                break;
            }

            case (int)UsingDisposePatternForm.AssignedParameter:
                using (AssignedParameterResource r = new AssignedParameterResource { P = p })
                {
                    o[1] = 1;
                }

                break;
            case (int)UsingDisposePatternForm.InParameter:
                using (InParameterResource r = new InParameterResource { P = p })
                {
                    o[1] = 1;
                }

                break;
            case (int)UsingDisposePatternForm.DefaultValueBesideParams:
                using (BesideParamsResource r = new BesideParamsResource { P = p })
                {
                    o[1] = 1;
                }

                break;
            case (int)UsingDisposePatternForm.Ambiguous:
                using (AmbiguousResource r = new AmbiguousResource { P = p })
                {
                    o[1] = 1;
                }

                break;
            case (int)UsingDisposePatternForm.PrivateMethod:
                using (PrivateMethodResource r = new PrivateMethodResource { P = p })
                {
                    o[1] = 1;
                }

                break;
            case (int)UsingDisposePatternForm.MethodWithResult:
                using (MethodWithResultResource r = new MethodWithResultResource { P = p })
                {
                    o[1] = 1;
                }

                break;
            case (int)UsingDisposePatternForm.ResultBeforeDefaultValue:
                using (ResultBeforeDefaultValueResource r = new ResultBeforeDefaultValueResource { P = p })
                {
                    o[1] = 1;
                }

                break;
            case (int)UsingDisposePatternForm.OperatorMacroBody:
                using (OperatorMacroBodyResource r = new OperatorMacroBodyResource { P = p })
                {
                    o[1] = 1;
                }

                break;
        }
    }
}
