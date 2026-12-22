// The body of each method of Forms is one % (or one explicit conversion) in the context its name says;
// OverflowContextTests asks whether C# runs it checked. The remainder is the form that Roslyn does not mark as checked.
using System;

namespace OverflowContextForms;

public enum Small : byte
{
    Low = 0,
    High = 200
}

public static class Forms
{
    public static int Plain(int a, int b) => a % b;

    public static int CheckedExpression(int a, int b) => checked(a % b);

    public static int UncheckedExpression(int a, int b) => unchecked(a % b);

    public static int CheckedBlock(int a, int b)
    {
        checked
        {
            return a % b;
        }
    }

    public static int UncheckedBlock(int a, int b)
    {
        unchecked
        {
            return a % b;
        }
    }

    public static int UncheckedInsideChecked(int a, int b)
    {
        checked
        {
            return unchecked(a % b);
        }
    }

    public static int CheckedInsideUnchecked(int a, int b) => unchecked(checked(a % b));

    public static int UncheckedBlockInsideChecked(int a, int b)
    {
        checked
        {
            unchecked
            {
                return a % b;
            }
        }
    }

    public static int InLambdaOfCheckedBlock(int a, int b)
    {
        checked
        {
            Func<int> f = () => a % b;
            return f();
        }
    }

    public static int InLocalFunctionOfCheckedBlock(int a, int b)
    {
        checked
        {
            int F() => a % b;
            return F();
        }
    }

    public static int CalleeOfCheckedBlock(int a, int b)
    {
        checked
        {
            return Callee(a, b);
        }
    }

    // A method called from a checked block follows its own context, not the caller's
    private static int Callee(int a, int b) => a % b;

    public static Small EnumInPlain(int i) => (Small)i;

    public static Small EnumInChecked(int i) => checked((Small)i);

    public static Small EnumInUnchecked(int i) => unchecked((Small)i);

    public static byte EnumToByteInChecked(Small s) => checked((byte)s);

    public static byte? NullableInChecked(int? i) => checked((byte?)i);

    public static int ShiftCompoundInChecked(byte b)
    {
        checked
        {
            b <<= 1;
            return b;
        }
    }

    public static int ShiftCompoundInPlain(byte b)
    {
        b <<= 1;
        return b;
    }

    public static int RemainderCompoundInChecked(int a, int b)
    {
        checked
        {
            a %= b;
            return a;
        }
    }
}
