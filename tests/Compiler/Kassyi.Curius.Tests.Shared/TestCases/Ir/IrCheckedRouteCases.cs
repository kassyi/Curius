namespace IrCheckedRoute;

// Each method has one form whose spelling depends on the overflow context, as the IR route sees it: IrBodyLowering
// leaves a body with a checked operation, or with checked(x) / unchecked(x), to the syntax route. A checked or
// unchecked statement is an opaque statement of the IR, whatever it holds
public static class Cases
{
    public static void Unchecked(int a) { int x = a + 1; }
    public static void Widening(int a) { long x = a; }
    public static void CheckedSum(int a) { int x = checked(a + 1); }
    public static void CheckedConversion(int a) { int x = checked((byte)a); }
    public static void CheckedRemainder(int a, int b) { int x = checked(a % b); }
    public static void CheckedNegation(int a) { int x = checked(-a); }
    public static void UncheckedExpression(int a) { int x = unchecked(a + 1); }
    public static void CheckedWrapperOnly(int a) { int x = checked(a); }
}
