// Each getter of ReceiverGetters uses a part of its struct in one form; the first group changes the struct, the second one
// only reads it near the same forms. ManagedReceiverGetterPlanTests checks how the managed path reports a read of each
// (Reads), which decides whether the getter runs on the element itself or on its value
#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ManagedReceiverGetterCases;

[InlineArray(2)]
public struct Pair2
{
    private int _element;
}

public interface ICounter
{
    int Next { get; }

    void Bump();
}

public struct Counter : ICounter
{
    public int N;

    public int Next
    {
        get
        {
            N++;
            return N;
        }
    }

    public readonly int Twice => N * 2;

    public int Length
    {
        get
        {
            N++;
            return 2;
        }
    }

    public readonly int this[int i] => N + i;

    public void Bump() => N++;

    public Counter GetEnumerator()
    {
        N++;
        return this;
    }

    public readonly int Current => 0;

    public readonly bool MoveNext() => false;

    public void Deconstruct(out int first, out int second)
    {
        N++;
        first = N;
        second = 0;
    }

    public void operator +=(int v) => N += v;
}

public static class IntExtensions
{
    public static void BumpOld(this ref int v) => v++;

    extension(ref int v)
    {
        public void BumpNew() => v++;

        public int NextNew
        {
            get
            {
                v++;
                return v;
            }
        }
    }

    extension(int v)
    {
        public int PlusOne => v + 1;
    }
}

public ref struct RefHolder
{
    public ref Counter Writable;
    public ref readonly Counter ReadOnly;
    public readonly ref Counter Fixed;
}

public struct ConstrainedGetters<T>
    where T : struct, ICounter
{
    public T Value;

    public int CallsMethod
    {
        get
        {
            Value.Bump();
            return 1;
        }
    }

    public int ReadsGetter => Value.Next;
}

public unsafe partial struct ReceiverGetters
{
    public int[] Data;
    public int A;
    public int B;
    public int? Optional;
    public Counter K;
    public Counter L;
    public readonly Counter Frozen;
    public Pair2 I;
    public Pair2 J;
    public int* Pointer;
    public fixed int F[2];

    [UnscopedRef]
    public ref int RefToA => ref A;

    [UnscopedRef]
    public ref readonly int ReadOnlyRefToA => ref A;

    [UnscopedRef]
    public Span<int> SpanOfI => I;

    // --- Changes ---

    public int RefConditionalStep { get { (B > 0 ? ref A : ref B)++; return 1; } }

    public int RefConditionalNested { get { (B > 0 ? ref A : ref (B < 0 ? ref A : ref B)) = 7; return 1; } }

    public int RefConditionalLocal { get { ref int z = ref (B > 0 ? ref A : ref B); z++; return 1; } }

    public int RefConditionalField { get { (B > 0 ? ref K : ref L).N += 3; return 1; } }

    public int RefConditionalCall { get { (B > 0 ? ref K : ref L).Bump(); return 1; } }

    public int RefConditionalGetter => (B > 0 ? ref K : ref L).Next;

    public int RefConditionalDeconstruction { get { ((B > 0 ? ref A : ref B), _) = (7, 1); return 1; } }

    public int RefConditionalArgument { get { Step(ref (B > 0 ? ref A : ref B)); return 1; } }

    public int RefConditionalOfArrays { get { (B > 0 ? ref I : ref J)[0]++; return 1; } }

    public int RefConditionalOfReferences { get { (B > 0 ? ref Data : ref Data) = []; return 1; } }

    public int RefAssignmentValue { get { ref int z = ref B; (z = ref A)++; return 1; } }

    public int InlineArrayElement { get { I[0]++; return 1; } }

    public int InlineArrayFromEnd { get { I[^1]++; return 1; } }

    public int InlineArrayElementRef { get { ref int e = ref I[1]; e++; return 1; } }

    public int InlineArraySpanLocal { get { Span<int> s = I; s[0]++; return 1; } }

    public int InlineArraySpanArgument { get { StepFirst(I); return 1; } }

    public int InlineArraySpanElement { get { ((Span<int>)I)[0]++; return 1; } }

    public int InlineArraySpanFromEnd { get { ((Span<int>)I)[^1]++; return 1; } }

    // Only reads: the plan does not follow a slice, and an update is right for a getter that reads as well
    public int InlineArraySpanSlice => ((Span<int>)I).Slice(1)[0];

    public int InlineArrayRangeElement { get { I[..][0]++; return 1; } }

    public int InlineArrayRangeOfRange { get { I[..][1..][0]++; return 1; } }

    public int InlineArrayRangeFill { get { I[0..1].Fill(9); return 1; } }

    public int InlineArrayForEachRef { get { foreach (ref int e in I) { e++; } return 1; } }

    public int InlineArraySpanForEachRef { get { foreach (ref int e in (Span<int>)I) { e++; } return 1; } }

    public int FixedBufferElement { get { F[0]++; return 1; } }

    public int FixedBufferElementRef { get { ref int e = ref F[1]; e++; return 1; } }

    public int FixedBufferStatement { get { fixed (int* p = F) { p[0]++; } return 1; } }

    public int AddressOfField { get { fixed (int* p = &A) { (*p)++; } return 1; } }

    public int RefProperty { get { RefToA++; return 1; } }

    public int SpanProperty { get { SpanOfI[0]++; return 1; } }

    public int OldExtension { get { A.BumpOld(); return 1; } }

    public int NewExtension { get { A.BumpNew(); return 1; } }

    public int NewExtensionGetter => A.NextNew;

    public int CompoundOperator { get { K += 2; return 1; } }

    public int ImplicitIndexer => K[^1];

    public int BackingField { get { field++; return field; } set; }

    public partial int PartialProperty { get; }

    public partial int PartialProperty { get { A++; return A; } }

    public int CoalesceAssignment { get { Optional ??= 3; return 1; } }

    public int AsRefOfIn { get { Unsafe.AsRef(in A)++; return 1; } }

    public int SpanOfField { get { MemoryMarshal.CreateSpan(ref A, 1)[0]++; return 1; } }

    // GetEnumerator, Deconstruct and the getter of a pattern run on the variable or on a copy of it, as the C# compiler
    // likes: they are taken as changes, since only the element itself gives its result in both cases
    public int ForEachOfStruct { get { foreach (var x in K) { } return 1; } }

    public int DeconstructCall { get { var (x, y) = K; return x + y; } }

    public int PatternWithGetter => K is { Next: 1 } ? 1 : 0;

    // --- Reads only ---

    public int RefConditionalRead => (B > 0 ? ref A : ref B) + 1;

    public int ConditionalRead => B > 0 ? A : B;

    public int RefReadonlyLocal { get { ref readonly int z = ref A; return z; } }

    public int RefReadonlyConditionalLocal { get { ref readonly int z = ref (B > 0 ? ref A : ref B); return z; } }

    public int RefPropertyRead => RefToA + 1;

    public int ReadonlyRefPropertyRead => ReadOnlyRefToA + 1;

    public int InlineArrayRead => I[0] + I[A];

    public int InlineArrayCopy { get { var t = I; t[0]++; return t[0]; } }

    public int InlineArrayForEach { get { int s = 0; foreach (int e in I) { s += e; } return s; } }

    public int InlineArrayReadOnlySpan { get { ReadOnlySpan<int> s = I; return s[0]; } }

    public int InlineArraySpanElementRead => ((Span<int>)I)[0];

    public int InlineArraySpanLength => ((Span<int>)I).Length;

    public int FixedBufferRead => F[0] + F[A];

    public int PointerElementWrite { get { Pointer[A]++; return 1; } }

    public int PointerIndirectionWrite { get { (*Pointer)++; return 1; } }

    public int StackAllocSize { get { int* p = stackalloc int[A + 1]; return p[0]; } }

    public int ArrayElementWrite { get { Data[A]++; return 1; } }

    public int BackingFieldRead { get => field + 1; set; }

    public partial int PartialPropertyRead { get; }

    public partial int PartialPropertyRead => A + 1;

    public int CopyThenCall { get { var t = K; t.Bump(); return t.N; } }

    public int CastThenCall { get { ((Counter)K).Bump(); return 1; } }

    public int CopyOfThis { get { var t = this; t.A++; return t.A; } }

    public int WithCopy { get { var t = K with { N = 9 }; return t.N; } }

    public int ReadonlyField { get { Frozen.Bump(); return Frozen.Next; } }

    public int ReadonlyGetter => K.Twice;

    public int ExtensionByValue => A.PlusOne;

    public int PatternWithField => K is { N: 1 } ? 1 : 0;

    public int SwitchOnField => A switch { 0 => 1, 1 when B > 0 => 2, _ => 3 };

    public int LoopCondition { get { int c = 0; while (c < A) { c++; } return c; } }

    public int NameOfField => nameof(A).Length;

    public int Interpolated => $"{A}{K.N}".Length;

    public int TupleValue { get { var (x, y) = (A, B); return x + y; } }

    private static void Step(ref int v) => v++;

    private static void StepFirst(Span<int> s) => s[0]++;
}

public static class Accesses
{
    public static void Reads(ReceiverGetters[] a, ConstrainedGetters<Counter>[] c, int i)
    {
        _ = a[i].RefConditionalStep;
        _ = a[i].RefConditionalNested;
        _ = a[i].RefConditionalLocal;
        _ = a[i].RefConditionalField;
        _ = a[i].RefConditionalCall;
        _ = a[i].RefConditionalGetter;
        _ = a[i].RefConditionalDeconstruction;
        _ = a[i].RefConditionalArgument;
        _ = a[i].RefConditionalOfArrays;
        _ = a[i].RefConditionalOfReferences;
        _ = a[i].RefAssignmentValue;
        _ = a[i].InlineArrayElement;
        _ = a[i].InlineArrayFromEnd;
        _ = a[i].InlineArrayElementRef;
        _ = a[i].InlineArraySpanLocal;
        _ = a[i].InlineArraySpanArgument;
        _ = a[i].InlineArraySpanElement;
        _ = a[i].InlineArraySpanFromEnd;
        _ = a[i].InlineArraySpanSlice;
        _ = a[i].InlineArrayRangeElement;
        _ = a[i].InlineArrayRangeOfRange;
        _ = a[i].InlineArrayRangeFill;
        _ = a[i].InlineArrayForEachRef;
        _ = a[i].InlineArraySpanForEachRef;
        _ = a[i].FixedBufferElement;
        _ = a[i].FixedBufferElementRef;
        _ = a[i].FixedBufferStatement;
        _ = a[i].AddressOfField;
        _ = a[i].RefProperty;
        _ = a[i].SpanProperty;
        _ = a[i].OldExtension;
        _ = a[i].NewExtension;
        _ = a[i].NewExtensionGetter;
        _ = a[i].CompoundOperator;
        _ = a[i].ImplicitIndexer;
        _ = a[i].BackingField;
        _ = a[i].PartialProperty;
        _ = a[i].CoalesceAssignment;
        _ = a[i].AsRefOfIn;
        _ = a[i].SpanOfField;
        _ = a[i].ForEachOfStruct;
        _ = a[i].DeconstructCall;
        _ = a[i].PatternWithGetter;
        _ = c[i].CallsMethod;
        _ = c[i].ReadsGetter;

        _ = a[i].RefConditionalRead;
        _ = a[i].ConditionalRead;
        _ = a[i].RefReadonlyLocal;
        _ = a[i].RefReadonlyConditionalLocal;
        _ = a[i].RefPropertyRead;
        _ = a[i].ReadonlyRefPropertyRead;
        _ = a[i].InlineArrayRead;
        _ = a[i].InlineArrayCopy;
        _ = a[i].InlineArrayForEach;
        _ = a[i].InlineArrayReadOnlySpan;
        _ = a[i].InlineArraySpanElementRead;
        _ = a[i].InlineArraySpanLength;
        _ = a[i].FixedBufferRead;
        _ = a[i].PointerElementWrite;
        _ = a[i].PointerIndirectionWrite;
        _ = a[i].StackAllocSize;
        _ = a[i].ArrayElementWrite;
        _ = a[i].BackingFieldRead;
        _ = a[i].PartialPropertyRead;
        _ = a[i].CopyThenCall;
        _ = a[i].CastThenCall;
        _ = a[i].CopyOfThis;
        _ = a[i].WithCopy;
        _ = a[i].ReadonlyField;
        _ = a[i].ReadonlyGetter;
        _ = a[i].ExtensionByValue;
        _ = a[i].PatternWithField;
        _ = a[i].SwitchOnField;
        _ = a[i].LoopCondition;
        _ = a[i].NameOfField;
        _ = a[i].Interpolated;
        _ = a[i].TupleValue;
    }

    // A getter of a type parameter runs the getter of the type argument on the variable
    public static int ConstrainedGetter<T>(T[] a, int i)
        where T : struct, ICounter => a[i].Next;

    // The variable that a ref field refers to is readonly only where the reference is
    public static int ThroughRefField(ref RefHolder h) => h.Writable.Next;

    public static int ThroughRefReadonlyField(ref RefHolder h) => h.ReadOnly.Next;

    public static int ThroughFixedRefField(ref RefHolder h) => h.Fixed.Next;

    public static int ThroughRefFieldOfIn(in RefHolder h) => h.Writable.Next;
}
