using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>Two ints in the element itself.</summary>
[InlineArray(2)]
public struct ReferenceFormPair
{
    private int _element;
}

/// <summary>A field of <see cref="ReferenceFormCell"/> with a method and a getter that change it.</summary>
public partial struct ReferenceFormCounter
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

    [GpuDeviceFunction]
    public void Bump() => N++;
}

/// <summary>
/// A struct whose getters use a part of it through a reference: a <c>ref</c> conditional, an inline array,
/// a fixed-size buffer and a property that returns a reference. The first two groups change the
/// struct; the last one only reads it near the same forms.
/// </summary>
public unsafe partial struct ReferenceFormCell
{
    public int A;
    public int B;
    public ReferenceFormCounter K;
    public ReferenceFormCounter L;
    public ReferenceFormPair I;
    public ReferenceFormPair J;
    public fixed int F[2];
#pragma warning disable CS0436 // The compiler assemblies also define UnscopedRefAttribute; the source definition wins
    [UnscopedRef]
    public ref int RefToA => ref A;
#pragma warning restore CS0436
    // --- A ref conditional or another reference to a field ---

    public int ConditionalStep { get { (B > 9 ? ref A : ref B)++; return 1; } }

    public int ConditionalLocal { get { ref int z = ref (B > 9 ? ref A : ref B); z++; return 2; } }

    public int ConditionalField { get { (B > 9 ? ref K : ref L).N += 3; return 3; } }

    public int ConditionalCall { get { (B > 9 ? ref K : ref L).Bump(); return 4; } }

    public int ConditionalGetter => (B > 9 ? ref K : ref L).Next;

    public int ConditionalDeconstruction { get { ((B > 9 ? ref A : ref B), _) = (B + 7, 1); return 5; } }

    public int ConditionalArray { get { (B > 9 ? ref I : ref J)[0]++; return 7; } }

    public int RefPropertyStep { get { RefToA++; return 6; } }

    // --- An element of the inline array or of the fixed-size buffer ---

    public int ArrayElement { get { I[0]++; return 1; } }

    public int ArrayElementRef { get { ref int e = ref I[1]; e++; return 2; } }

    public int ArrayForEach { get { foreach (ref int e in I) { e++; } return 3; } }

    public int ConditionalArgument { get { Step(ref (B > 9 ? ref A : ref B)); return 4; } }

    public int FieldPointer { get { fixed (int* p = &A) { (*p)++; } return 5; } }

    public int BufferElement { get { F[0]++; return 6; } }

    public int BufferElementRef { get { ref int e = ref F[1]; e++; return 7; } }

    public int BufferPointer { get { fixed (int* p = F) { p[1]++; } return 8; } }

    // --- Reads only ---

    public int ConditionalRead => (B > 9 ? ref A : ref B) + 1;

    public int ConditionalFieldRead => (B > 9 ? ref K : ref L).N;

    public int ArrayRead => I[0] + I[1];

    public int ArrayCopy { get { var t = I; t[0]++; return t[0]; } }

    public int ArrayForEachRead { get { int s = 0; foreach (int e in I) { s += e; } return s; } }

    public int BufferRead => F[0] + F[1];

    public int CopyThenCall { get { var t = K; t.Bump(); return t.N; } }

    // Not readonly, so nothing but the body of the method says that it only reads: the getter runs on the element
    public int MethodThatReads => Sum();

    [GpuDeviceFunction]
    public static void Step(ref int v) => v++;

    [GpuDeviceFunction]
    public int Sum() => A + B;

    [GpuDeviceFunction]
    public readonly int Digest() =>
        A + B * 3 + K.N * 5 + L.N * 7 + I[0] * 11 + I[1] * 13 + J[0] * 17 + J[1] * 19 + F[0] * 23 + F[1] * 29;
}

/// <summary>
/// Differential kernels for a getter that changes, or only reads, its struct through a reference to a part of it.
/// </summary>
[SkipSnapshotConsistency("Verified by ReferenceFormGetterTests, which compares every path with the C# oracle")]
public static partial class ReferenceFormGetterKernels
{
    /// <summary>The columns of every kernel of this class: one row of this many values for each thread.</summary>
    public static readonly string[] Columns = ["c0", "c1", "c2", "c3", "c4", "c5", "c6", "c7"];

    private const int ColumnCount = 8;

    // Each column holds the value of a getter and what the element holds after it. Every thread has its own element
    [GpuKernel]
    public static void ChangingReferencesKernel(int[] dst, ReferenceFormCell[] cells, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int row = t * ColumnCount;
        int v = cells[t].ConditionalStep;
        dst[row + 0] = v * 100000 + cells[t].Digest();
        v = cells[t].ConditionalLocal;
        dst[row + 1] = v * 100000 + cells[t].Digest();
        v = cells[t].ConditionalField;
        dst[row + 2] = v * 100000 + cells[t].Digest();
        v = cells[t].ConditionalCall;
        dst[row + 3] = v * 100000 + cells[t].Digest();
        v = cells[t].ConditionalGetter;
        dst[row + 4] = v * 100000 + cells[t].Digest();
        v = cells[t].ConditionalArray;
        dst[row + 5] = v * 100000 + cells[t].Digest();
        v = cells[t].RefPropertyStep;
        dst[row + 6] = v * 100000 + cells[t].Digest();
        v = cells[t].ConditionalDeconstruction;
        dst[row + 7] = v * 100000 + cells[t].Digest();
    }

    [GpuKernel]
    public static void ChangingElementsKernel(int[] dst, ReferenceFormCell[] cells, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int row = t * ColumnCount;
        int v = cells[t].ArrayElement;
        dst[row + 0] = v * 100000 + cells[t].Digest();
        v = cells[t].ArrayElementRef;
        dst[row + 1] = v * 100000 + cells[t].Digest();
        v = cells[t].ArrayForEach;
        dst[row + 2] = v * 100000 + cells[t].Digest();
        v = cells[t].ConditionalArgument;
        dst[row + 3] = v * 100000 + cells[t].Digest();
        v = cells[t].FieldPointer;
        dst[row + 4] = v * 100000 + cells[t].Digest();
        v = cells[t].BufferElement;
        dst[row + 5] = v * 100000 + cells[t].Digest();
        v = cells[t].BufferElementRef;
        dst[row + 6] = v * 100000 + cells[t].Digest();
        v = cells[t].BufferPointer;
        dst[row + 7] = v * 100000 + cells[t].Digest();
    }

    // Every thread reads the same element: a getter that only reads it is not a data race
    [GpuKernel]
    public static void ReadingKernel(int[] dst, ReferenceFormCell[] cells, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int row = t * ColumnCount;
        dst[row + 0] = cells[0].ConditionalRead;
        dst[row + 1] = cells[0].ConditionalFieldRead;
        dst[row + 2] = cells[0].ArrayRead;
        dst[row + 3] = cells[0].ArrayCopy;
        dst[row + 4] = cells[0].ArrayForEachRead;
        dst[row + 5] = cells[0].BufferRead;
        dst[row + 6] = cells[0].CopyThenCall;
        dst[row + 7] = cells[0].MethodThatReads * 1000 + cells[0].Digest();
    }
}
