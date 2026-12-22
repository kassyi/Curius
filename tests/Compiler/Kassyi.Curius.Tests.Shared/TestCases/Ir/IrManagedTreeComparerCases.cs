#nullable enable

namespace IrManagedCases;

// Pairs of one method as the syntax route writes it (<Name>Legacy) and as the IR managed writer writes it (<Name>Ir),
// compared by IrManagedTreeComparer under one name. Plain methods: not in the IR corpus
public static class IrManagedTreeComparerCases
{
    public static int ExpressionBodyLegacy(int x) => x;
    public static int ExpressionBodyIr(int x) { return x; }

    public static void VoidExpressionBodyLegacy(int x) => Sink(x);
    public static void VoidExpressionBodyIr(int x) { Sink(x); }

    public static int ThrowExpressionBodyLegacy(int x) => throw new System.Exception();
    public static int ThrowExpressionBodyIr(int x) { throw new System.Exception(); }

    public static int DeclaratorsLegacy(int x) { int a = x, b = a, c = b; return c; }
    public static int DeclaratorsIr(int x) { int a = x; int b = a; int c = b; return c; }

    public static int KeywordTypeLegacy(int x) { global::System.Int32 y = x; return y; }
    public static int KeywordTypeIr(int x) { int y = x; return y; }

    public static int? NullableTypeLegacy(int? x) { global::System.Nullable<int> y = x; return y; }
    public static int? NullableTypeIr(int? x) { int? y = x; return y; }

    public static nint NativeIntegerLegacy(nint x) { nint y = x; return y; }
    public static nint NativeIntegerIr(nint x) { global::System.IntPtr y = x; return y; }

    public static int VerbatimIdentifierLegacy(int x) { return @x; }
    public static int VerbatimIdentifierIr(int x) { return x; }

    public static int CommentLegacy(int x) { /* c */ return x; // c
    }
    public static int CommentIr(int x) { return x; }

    public static int OtherVariableLegacy(int x, int y) { return x; }
    public static int OtherVariableIr(int x, int y) { return y; }

    public static long LiteralTextLegacy() { return 1L; }
#pragma warning disable CS0078 // The lower-case suffix is the point of the pair
    public static long LiteralTextIr() { return 1l; }
#pragma warning restore CS0078

    public static int HexLiteralLegacy() { return 0x10; }
    public static int HexLiteralIr() { return 16; }

    public static int ParenthesesLegacy(int x) { return (x); }
    public static int ParenthesesIr(int x) { return x; }

    public static int MissingElseLegacy(bool c, int x) { if (c) { return x; } else { return 0; } }
    public static int MissingElseIr(bool c, int x) { if (c) { return x; } return 0; }

    public static int BracesLegacy(bool c, int x) { if (c) { return x; } return 0; }
    public static int BracesIr(bool c, int x) { if (c) return x; return 0; }

    public static int SignatureTypeLegacy(global::System.Int32 x) { return x; }
    public static int SignatureTypeIr(int x) { return x; }

    private static void Sink(int x) { }
}
