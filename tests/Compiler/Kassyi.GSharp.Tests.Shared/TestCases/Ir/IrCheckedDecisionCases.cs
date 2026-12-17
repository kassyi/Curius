namespace IrCheckedDecisionCases;

public static class Checked
{
    public static void AddInt(int a, int b, int[] r) { r[0] = checked(a + b); }
    public static void AddIntUnchecked(int a, int b, int[] r) { r[0] = unchecked(a + b); }
    public static void AddUInt(uint a, uint b, uint[] r) { r[0] = checked(a + b); }
    public static void AddUIntUnchecked(uint a, uint b, uint[] r) { r[0] = unchecked(a + b); }
    public static void MultiplyLong(long a, long b, long[] r) { r[0] = checked(a * b); }
    public static void NegateInt(int a, int[] r) { r[0] = checked(-a); }
    public static void DivideInt(int a, int b, int[] r) { r[0] = checked(a / b); }
    public static void DivideByMinusOne(int a, int[] r) { r[0] = checked(a / -1); }
    public static void RemainderInt(int a, int b, int[] r) { r[0] = checked(a % b); }
    public static void AddBytes(byte a, byte b, int[] r) { r[0] = checked(a + b); }
}
