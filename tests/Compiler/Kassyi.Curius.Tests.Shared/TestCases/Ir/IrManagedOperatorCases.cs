#nullable enable
using System;
using Kassyi.Curius.Core;

namespace IrManagedCases;

public static unsafe partial class IrManagedOperatorCases
{
    public enum Small : byte { A = 1, B = 2 }
    public struct Money
    {
        public int V;
        public static Money operator +(Money a, Money b) => a;
        public static Money operator -(Money a) => a;
        public static implicit operator Money(int v) => default;
        public static explicit operator int(Money m) => 0;
        public static explicit operator long(Money m) => 0L;
    }

    [GpuDeviceFunction] public static int DivInt(int x, int y) => x / y;
    [GpuDeviceFunction] public static int RemInt(int x, int y) => x % y;
    [GpuDeviceFunction] public static long DivLong(long x, long y) => x / y;
    [GpuDeviceFunction] public static long RemMixed(long x, int y) => x % y;
    [GpuDeviceFunction] public static nint DivNint(nint x, nint y) => x / y;
    [GpuDeviceFunction] public static nint RemNint(nint x, nint y) => x % y;
    [GpuDeviceFunction] public static uint DivUint(uint x, uint y) => x / y;
    [GpuDeviceFunction] public static ulong RemUlong(ulong x, ulong y) => x % y;
    [GpuDeviceFunction] public static nuint DivNuint(nuint x, nuint y) => x / y;
    [GpuDeviceFunction] public static long DivUintInt(uint x, int y) => x / y;
    [GpuDeviceFunction] public static int DivShort(short x, short y) => x / y;
    [GpuDeviceFunction] public static int DivSbyteInt(sbyte x, int y) => x / y;
    [GpuDeviceFunction] public static int DivIntSbyte(int x, sbyte y) => x / y;
    [GpuDeviceFunction] public static int DivByConstant(int x) => x / 3;
    [GpuDeviceFunction] public static int DivByMinusOne(int x) => x / -1;
    [GpuDeviceFunction] public static int DivOfConstant(int y) => 100 / y;
    [GpuDeviceFunction] public static int DivOfMin(int y) => -2147483648 / y;
    [GpuDeviceFunction] public static int DivConstants() => 7 / 2;
    [GpuDeviceFunction] public static float DivFloat(float x, float y) => x / y;
    [GpuDeviceFunction] public static double RemDouble(double x, double y) => x % y;
    [GpuDeviceFunction] public static float RemFloatInt(float x, int y) => x % y;
    [GpuDeviceFunction] public static double DivByZeroConstant() => 1.0 / 0.0;
    [GpuDeviceFunction] public static int DivNested(int x, int y, int z) => (x / y) / (z % x);
    [GpuDeviceFunction] public static int DivOfSum(int x, int y, int z) => (x + y) / (z - x);
    [GpuDeviceFunction] public static int? DivLifted(int? x, int? y) => x / y;
    [GpuDeviceFunction] public static int DivChecked(int x, int y) => checked(x / y);
    [GpuDeviceFunction] public static int AddChecked(int x, int y) => checked(x + y);
    [GpuDeviceFunction] public static int AddUnchecked(int x, int y) => unchecked(x + y);
    [GpuDeviceFunction] public static int CastUnchecked() => unchecked((int)0xFFFFFFFF);
    [GpuDeviceFunction] public static int UncheckedBlock(int x, int y) { unchecked { return x + y; } }

    [GpuDeviceFunction] public static int Arithmetic(int x, int y, int z) => x + y * z - x;
    [GpuDeviceFunction] public static int Grouped(int x, int y, int z) => (x + y) * (z - x);
    [GpuDeviceFunction] public static int RightGrouped(int x, int y, int z) => x - (y - z);
    [GpuDeviceFunction] public static int Bits(int x, int y) => (x & y) | (x ^ ~y);
    [GpuDeviceFunction] public static int Shifts(int x, int n) => (x << n) + (x >> n) + (x >>> n);
    [GpuDeviceFunction] public static long ShiftLong(long x, int n) => x << 64 | x >>> n;
    [GpuDeviceFunction] public static int ShiftByte(byte x, int n) => x << n;
    [GpuDeviceFunction] public static bool Compare(int x, long y) => x < y == (x >= 0) != (y <= 1 || x > 2);
    [GpuDeviceFunction] public static bool CompareFloat(float x, double y) => x == y && !(x != y);
    [GpuDeviceFunction] public static bool BoolBits(bool a, bool b) => a & b | a ^ !b;
    [GpuDeviceFunction] public static int Narrow(byte x, sbyte y) => x + y;
    [GpuDeviceFunction] public static byte NarrowCast(byte x, byte y) => (byte)(x + y);
    [GpuDeviceFunction] public static long MixedSign(int x, uint y) => x + y;
    [GpuDeviceFunction] public static int CharMath(char c) => c - '0';
    [GpuDeviceFunction] public static int Negate(int x) => -x;
    [GpuDeviceFunction] public static int NegateNegate(int x) => - -x;
    [GpuDeviceFunction] public static int MinusNegate(int x, int y) => x - -y + +y;
    [GpuDeviceFunction] public static long NegateUint(uint x) => -x;
    [GpuDeviceFunction] public static int MinLiteral() => -2147483648;
    [GpuDeviceFunction] public static long MinLongLiteral() => -9223372036854775808;
    [GpuDeviceFunction] public static int NegativeLiteral() => -1;
    [GpuDeviceFunction] public static byte ConstantToByte() => 1 + 2;
    [GpuDeviceFunction] public static Small EnumOr(Small a, Small b) => a | b;
    [GpuDeviceFunction] public static Small EnumNot(Small a) => ~a;
    [GpuDeviceFunction] public static int EnumMinus(Small a, Small b) => a - b;
    [GpuDeviceFunction] public static Small EnumPlus(Small a) => a + 1;
    [GpuDeviceFunction] public static bool EnumZero(Small a) => a != 0;

    [GpuDeviceFunction] public static int Conditional(bool c, int x, int y) => c ? x : y;
    [GpuDeviceFunction] public static long ConditionalMixed(bool c, int x, long y) => c ? x : y;
    [GpuDeviceFunction] public static byte ConditionalTarget(bool c) { byte b = (byte)(c ? 1 : 2); return b; }
    [GpuDeviceFunction] public static int ConditionalNested(bool c, bool d, int x) => c ? d ? x : 1 : (d ? 2 : x);
    [GpuDeviceFunction] public static int? ConditionalNullable(bool c, int x) => c ? x : null;
    [GpuDeviceFunction] public static int ConditionalRef(bool c, int x, int y) => (c ? ref x : ref y);
    [GpuDeviceFunction] public static int ConditionalDivide(bool c, int x, int y) => c ? x / y : x % y;

    [GpuDeviceFunction] public static int FloatToInt(float x) => (int)x;
    [GpuDeviceFunction] public static float IntToFloat(int x) => (float)x;
    [GpuDeviceFunction] public static double Widen(int x) => x;
    [GpuDeviceFunction] public static int SameCast(int x) => (int)x;
    [GpuDeviceFunction] public static byte DoubleCast(int x) => (byte)(sbyte)x;
    [GpuDeviceFunction] public static int NegativeCast() => (int)-1L;
    [GpuDeviceFunction] public static Small ToEnum(int x) => (Small)x;
    [GpuDeviceFunction] public static int FromEnum(Small x) => (int)x;
    [GpuDeviceFunction] public static nint ToNint(int x) => (nint)x;
    [GpuDeviceFunction] public static IntPtr ToIntPtr(long x) => (IntPtr)x;
    [GpuDeviceFunction] public static int? ToNullable(int x) => (int?)x;
    [GpuDeviceFunction] public static int? ToNullableImplicit(int x) => x;
    [GpuDeviceFunction] public static long? NullableWiden(int x) => x;
    [GpuDeviceFunction] public static int FromNullable(int? x) => (int)x;
    [GpuDeviceFunction] public static int SystemCast(long x) => (Int32)x;
    [GpuDeviceFunction] public static object Box(int x) => (object)x;
    [GpuDeviceFunction] public static int Unbox(object x) => (int)x;
    [GpuDeviceFunction] public static string NotNull(string? s) => (string)s!;
    [GpuDeviceFunction] public static T Generic<T>(object x) => (T)x;
    [GpuDeviceFunction] public static (int, int) TupleCast((long, long) t) => ((int, int))t;

    [GpuDeviceFunction] public static Money UserAdd(Money a, Money b) => a + b;
    [GpuDeviceFunction] public static Money UserNegate(Money a) => -a;
    [GpuDeviceFunction] public static Money UserImplicit(int x) => x;
    [GpuDeviceFunction] public static int UserExplicit(Money m) => (int)m;
    [GpuDeviceFunction] public static decimal DecimalAdd(decimal a, decimal b) => a + b;
    [GpuDeviceFunction] public static Half HalfAdd(Half a, Half b) => a + b;
    [GpuDeviceFunction] public static int* PointerAdd(int* p, int n) => p + n;
    [GpuDeviceFunction] public static long PointerMinus(int* p, int* q) => p - q;
    [GpuDeviceFunction] public static bool PointerNull(int* p) => p == null;
    [GpuDeviceFunction] public static long PointerCast(int* p) => (long)p;
    [GpuDeviceFunction] public static bool GenericLook(int a, int b, int c) => (a) < b == (b) > (c);
    [GpuDeviceFunction] public static int CastThenDivide(long x, int y) => (int)x / y;
    [GpuDeviceFunction] public static int NegateCast(long x) => -(int)x;
    [GpuDeviceFunction] public static int CastOfNegate(long x) => (int)(-x);
    [GpuDeviceFunction] public static int MinusLiteral(int x) => x - -1;
    [GpuDeviceFunction] public static int DivideInSum(int x, int y, int z) => x / y * z + x % y;
    [GpuDeviceFunction] public static int NegateDivide(int x, int y) => -(x / y);
    [GpuDeviceFunction] public static int MinFieldDivide(int y) => int.MinValue / y;
    [GpuDeviceFunction] public static int MinOverMinusOne(int x) => (x - x) / (x % 7 + 1);
    [GpuDeviceFunction] public static long DivideWidened(int x, int y) => (long)x / y;
    [GpuDeviceFunction] public static double DivideThenWiden(int x, int y) => x / y;
    [GpuDeviceFunction] public static byte DivideNarrow(int x, int y) => (byte)(x / y);
    [GpuDeviceFunction] public static nint DivideNintInt(nint x, int y) => x / y;
    [GpuDeviceFunction] public static bool NotOfAnd(bool a, bool b) => !(a && b);
    [GpuDeviceFunction] public static bool DivideInCondition(int x, int y) => y != 0 && x / y > 1;
    [GpuDeviceFunction] public static string Concat(string s, int x) => s + x;
    [GpuDeviceFunction] public static string ConcatStruct(string s, Money m) => s + m;
    [GpuDeviceFunction] public static bool TupleEquals((int, int) a, (int, int) b) => a == b;
    [GpuDeviceFunction] public static object BoxStruct(Money m) => m;
    [GpuDeviceFunction] public static bool StringEquals(string a, string b) => a == b;
    [GpuDeviceFunction] public static void SpanConvert(Span<int> s) { ReadOnlySpan<int> r = s; }
    [GpuDeviceFunction] public static Index FromEnd(int x) => ^x;
}
