#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential kernels that pass a C# value to an <c>in</c> parameter while the callee writes the variable that the
/// value was read from: <c>x</c>, <c>d</c>, <c>e</c>, <c>q</c> and <c>n</c> hold the input <c>x</c> or 3 and the callee
/// stores 9 into them. C# passes a copy of the value, so <c>o[0]</c> is <c>value * 10 + 9</c>. A value whose C++
/// text is an lvalue (<c>q.GetValueOrDefault(d)</c> is the conditional <c>(q.HasValue?q.Value:d)</c> of two lvalues, a
/// prefix <c>++x</c> is the variable itself) must be copied, as the values whose text is a prvalue are
/// (<c>q.GetValueOrDefault()</c> is <c>(q.HasValue?q.Value:T())</c>, which makes the copy itself).
/// </summary>
public static partial class InValueArgumentDifferentialKernels
{
    [GpuDeviceFunction]
    private static int SetInt(in int value, ref int variable)
    {
        variable = 9;
        return value * 10 + variable;
    }

    [GpuDeviceFunction]
    private static double SetDouble(in double value, ref double variable)
    {
        variable = 9;
        return value * 10 + variable;
    }

    [GpuDeviceFunction]
    private static int SetNullable(in int value, ref int? variable)
    {
        variable = 9;
        return value * 10 + variable.GetValueOrDefault();
    }

    [GpuDeviceFunction]
    private static int SetNullableIn(in int? value, ref int? variable)
    {
        variable = 9;
        return value.GetValueOrDefault() * 10 + variable.GetValueOrDefault();
    }

    [GpuDeviceFunction]
    private static int SetPair(in InValuePair value, ref InValuePair? variable)
    {
        variable = new InValuePair { A = 9, B = 9 };
        return value.A * 10 + variable.Value.A;
    }

    [GpuDeviceFunction]
    private static int SetPairOfMember(in int value, ref InValuePair? variable)
    {
        variable = new InValuePair { A = 9, B = 9 };
        return value * 10 + variable.Value.B;
    }

    [GpuDeviceFunction]
    private static int Increment(ref int variable)
    {
        variable += 1;
        return variable;
    }

    // q holds x and the fallback d is a variable: C# passes the value of q
    [GpuKernel]
    public static void GetValueOrDefaultOfVariableKernel(int[] o, int x)
    {
        int? q = x;
        int d = 3;
        o[0] = SetNullable(q.GetValueOrDefault(d), ref q);
    }

    // n is null, so the value is the fallback e, which the callee writes
    [GpuKernel]
    public static void GetValueOrDefaultFallbackKernel(int[] o, int x)
    {
        int? n = null;
        int e = x;
        o[0] = SetInt(n.GetValueOrDefault(e), ref e);
    }

    // The fallback has an effect, so the call is not the short conditional: a value that is a prvalue already
    [GpuKernel]
    public static void GetValueOrDefaultEffectFallbackKernel(int[] o, int x)
    {
        int? n = null;
        int e = x;
        o[0] = SetInt(n.GetValueOrDefault(Increment(ref e)), ref e);
    }

    [GpuKernel]
    public static void GetValueOrDefaultNoFallbackKernel(int[] o, int x)
    {
        int? q = x;
        o[0] = SetNullable(q.GetValueOrDefault(), ref q);
    }

    // The value is a struct: the conditional of an lvalue and a prvalue of a class type
    [GpuKernel]
    public static void GetValueOrDefaultOfStructKernel(int[] o, int x)
    {
        InValuePair? q = new InValuePair { A = x, B = x + 1 };
        o[0] = SetPair(q.GetValueOrDefault(), ref q);
    }

    // A member of the value is a member of the copy
    [GpuKernel]
    public static void MemberOfGetValueOrDefaultKernel(int[] o, int x)
    {
        InValuePair? q = new InValuePair { A = x, B = x + 1 };
        o[0] = SetPairOfMember(q.GetValueOrDefault().B, ref q);
    }

    // A method that writes its receiver writes the copy: q keeps x
    [GpuKernel]
    public static void GetValueOrDefaultReceiverKernel(int[] o, int x)
    {
        InValuePair? q = new InValuePair { A = x, B = x + 1 };
        int written = q.GetValueOrDefault().SetA(9);
        o[0] = q.Value.A * 10 + written;
    }

    [GpuKernel]
    public static void GetValueOrDefaultOfConstantKernel(int[] o, int x)
    {
        int? q = x;
        o[0] = SetNullable(q.GetValueOrDefault(3), ref q);
    }

    [GpuKernel]
    public static void CoalesceOfVariableKernel(int[] o, int x)
    {
        int? q = x;
        int d = 3;
        o[0] = SetNullable(q ?? d, ref q);
    }

    [GpuKernel]
    public static void ConditionalOfVariablesKernel(int[] o, int x, bool c)
    {
        int a = x;
        int b = 1;
        o[0] = SetInt(c ? a : b, ref a);
    }

    [GpuKernel]
    public static void PrefixIncrementKernel(int[] o, int x)
    {
        int a = x;
        o[0] = SetInt(++a, ref a);
    }

    [GpuKernel]
    public static void PrefixDecrementKernel(int[] o, int x)
    {
        int a = x;
        o[0] = SetInt(--a, ref a);
    }

    [GpuKernel]
    public static void PrefixIncrementOfDoubleKernel(int[] o, int x)
    {
        double a = x;
        o[0] = (int)SetDouble(++a, ref a);
    }

    [GpuKernel]
    public static void LiftedPrefixIncrementKernel(int[] o, int x)
    {
        int? q = x;
        o[0] = SetNullableIn(++q, ref q);
    }

    [GpuKernel]
    public static void PostfixIncrementKernel(int[] o, int x)
    {
        int a = x;
        o[0] = SetInt(a++, ref a);
    }

    [GpuKernel]
    public static void CompoundAssignmentKernel(int[] o, int x)
    {
        int a = x;
        o[0] = SetInt(a += 1, ref a);
    }

    [GpuKernel]
    public static void SimpleAssignmentKernel(int[] o, int x)
    {
        int a = x;
        o[0] = SetInt(a = 7, ref a);
    }
}

/// <summary>A value of a nullable, with a method that writes its receiver.</summary>
public partial struct InValuePair
{
    public int A;
    public int B;

    [GpuDeviceFunction]
    public int SetA(int value)
    {
        A = value;
        return A;
    }
}
