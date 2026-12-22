#nullable enable
using System;
using Kassyi.Curius.Core;

namespace IrManagedCases;

public static partial class IrManagedStatementCases
{
    public struct Pair { public int A; }

    [GpuDeviceFunction] public static int IfElse(bool c, int x, int y) { if (c) { return x; } else { return y; } }

    [GpuDeviceFunction] public static int IfWithoutBraces(bool c, int x, int y) { if (c) return x; return y; }

    [GpuDeviceFunction]
    public static int ElseIf(bool c, bool d, int x, int y, int z)
    {
        if (c) { return x; } else if (d) { return y; } else { return z; }
    }

    [GpuDeviceFunction] public static int WhileReturns(bool c, int x, int y) { while (c) { return x; } return y; }

    [GpuDeviceFunction] public static int WhileWithoutBraces(bool c, int x, int y) { while (c) return x; return y; }

    [GpuDeviceFunction] public static int NestedBlocks(int x) { { int y = x; { return y; } } }

    [GpuDeviceFunction]
    public static int SameNameInSiblingBlocks(bool c, int x)
    {
        if (c) { int y = x; return y; } else { int y = x; return y; }
    }

    [GpuDeviceFunction] public static int DeducedLocal(int x) { var y = x; return y; }

    [GpuDeviceFunction] public static int TwoDeclarators(int x) { int a = x, b = a; return b; }

#pragma warning disable CS0168 // The local is declared to show a declaration without an initializer
    [GpuDeviceFunction] public static int UninitializedLocal(int x) { int unused; return x; }
#pragma warning restore CS0168

    [GpuDeviceFunction] public static Pair StructLocal(Pair p) { Pair q = p; return q; }

    [GpuDeviceFunction] public static int SystemInt32Local(int x) { Int32 y = x; return y; }

    [GpuDeviceFunction] public static int? NullableLocal(int? p) { Nullable<int> n = p; return n; }

    [GpuDeviceFunction] public static nint NativeIntegerLocal(nint p) { nint n = p; return n; }

    [GpuDeviceFunction] public static int KeywordNames(int @class) { int @int = @class; return @int; }

    [GpuDeviceFunction]
    public static int CommentedBody(int x)
    {
        /* c */ return x; // c
    }

    [GpuDeviceFunction] public static long LongLiteral() { return 0x1F_FFL; }

    [GpuDeviceFunction] public static char CharLiteral() { return '\n'; }

    [GpuDeviceFunction] public static bool BoolLiteral() { return true; }

    [GpuDeviceFunction] public static double DoubleLiteral() { return 1.5e3; }

    [GpuDeviceFunction] public static float FloatLiteral() { return 1.5f; }

    [GpuDeviceFunction] public static void VoidReturn(bool c) { if (c) { return; } }

    [GpuDeviceFunction] public static int ExpressionBodiedLiteral() => 7;

    [GpuDeviceFunction]
    public static int ConditionalDirective(int x)
    {
#if CURIUS_NEVER_DEFINED
        return 0;
#endif
        return x;
    }

    [GpuDeviceFunction]
    public static int PragmaInBody(int x)
    {
#pragma warning disable CS0168
        int unused;
#pragma warning restore CS0168
        return x;
    }

    [GpuDeviceFunction]
    public static int PragmaBeforeSemicolon(int x) => x
#pragma warning disable CS0168
        ;
#pragma warning restore CS0168

    [GpuDeviceFunction] public static int ConstLocal() { const int k = 1; return k; }

    [GpuDeviceFunction] public static int ReadRef(ref int r) { return r; }

    [GpuDeviceFunction] public static ref int RefReturn(ref int r) => ref r;

    [GpuDeviceFunction] public static string NullForgiving(string? s) { return s!; }

    // Not a device function, so not in the IR corpus: the C++ syntax route spells the type of a scoped local as void
    // (#2994), which the C++ IR route does not, and the corpus comparison of the C++ routes allows no such difference
    public static int ScopedLocal(Span<int> span) { scoped Span<int> s = span; return 0; }

    [GpuDeviceFunction] public static int DefaultLocal() { int y = default; return y; }

    [GpuDeviceFunction] public static string? NullLocal() { string? s = null; return s; }
}

public partial struct IrManagedThisCase
{
    public int A;

    [GpuDeviceFunction] public IrManagedThisCase Self() { return this; }
}
