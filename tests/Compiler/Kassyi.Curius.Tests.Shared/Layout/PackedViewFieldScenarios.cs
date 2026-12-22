#nullable enable
using System;
using System.Collections.Immutable;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// The kernels of <see cref="PackedViewFieldKernels"/>, which read an array, a view of memory or a struct out of a
/// field at an odd offset of a packed struct, with the values C# computes: each scenario launches its kernel through
/// the runner it is given (the build's own path, or the managed fallback) and checks the result. The expected values are written
/// out, not computed by the same C#, so that a path that agrees with a wrong oracle still fails.
/// </summary>
internal static class PackedViewFieldScenarios
{
    private const uint Threads = 4;

    /// <summary>The names of the scenarios.</summary>
    public static TheoryData<string> Names =>
    [
        nameof(ElementAndLength),
        nameof(VolatileArray),
        nameof(VolatileArrayArgument),
        nameof(ElementWrite),
        nameof(ElementRef),
        nameof(SegmentElementWrite),
        nameof(ForEach),
        nameof(LocalCopy),
        nameof(ValueParameter),
        nameof(InParameter),
        nameof(RefParameter),
        nameof(MemberFunction),
        nameof(Nested),
        nameof(Segment),
        nameof(Memory),
        nameof(ImmutableArray),
        nameof(Argument),
        nameof(SpanConversion),
        nameof(AsSpan),
        nameof(KernelParameter),
        nameof(ObjectCreation),
        nameof(FusedSourceInParameter),
        nameof(FieldAssignment),
        nameof(PackFour),
        nameof(PackEight),
        nameof(EmptyArray),
        nameof(StructValue),
        nameof(StructArgument),
        nameof(StructField),
        nameof(StructAssignment),
        nameof(InlineArrayForEach),
        nameof(NullableRead),
        nameof(OptionalMemory),
        nameof(NullableAssign),
        nameof(NullableCompound),
        nameof(NullableCoalesceAssign),
        nameof(NullableStructValue),
        nameof(NullableBag),
    ];

    /// <summary>Runs the scenario <paramref name="name"/>, launching its kernel with <paramref name="run"/>.</summary>
    public static void Run(string name, Action<Action> run)
    {
        switch (name)
        {
            case nameof(ElementAndLength):
                ElementAndLength(run);
                break;
            case nameof(VolatileArray):
                VolatileArray(run);
                break;
            case nameof(VolatileArrayArgument):
                VolatileArrayArgument(run);
                break;
            case nameof(ElementWrite):
                ElementWrite(run);
                break;
            case nameof(ElementRef):
                ElementRef(run);
                break;
            case nameof(SegmentElementWrite):
                SegmentElementWrite(run);
                break;
            case nameof(ForEach):
                ForEach(run);
                break;
            case nameof(LocalCopy):
                LocalCopy(run);
                break;
            case nameof(ValueParameter):
                ValueParameter(run);
                break;
            case nameof(InParameter):
                InParameter(run);
                break;
            case nameof(RefParameter):
                RefParameter(run);
                break;
            case nameof(MemberFunction):
                MemberFunction(run);
                break;
            case nameof(Nested):
                Nested(run);
                break;
            case nameof(Segment):
                Segment(run);
                break;
            case nameof(Memory):
                Memory(run);
                break;
            case nameof(ImmutableArray):
                ImmutableArray(run);
                break;
            case nameof(Argument):
                Argument(run);
                break;
            case nameof(SpanConversion):
                SpanConversion(run);
                break;
            case nameof(AsSpan):
                AsSpan(run);
                break;
            case nameof(KernelParameter):
                KernelParameter(run);
                break;
            case nameof(ObjectCreation):
                ObjectCreation(run);
                break;
            case nameof(FusedSourceInParameter):
                FusedSourceInParameter(run);
                break;
            case nameof(FieldAssignment):
                FieldAssignment(run);
                break;
            case nameof(PackFour):
                PackFour(run);
                break;
            case nameof(PackEight):
                PackEight(run);
                break;
            case nameof(EmptyArray):
                EmptyArray(run);
                break;
            case nameof(StructValue):
                StructValue(run);
                break;
            case nameof(StructArgument):
                StructArgument(run);
                break;
            case nameof(StructField):
                StructField(run);
                break;
            case nameof(StructAssignment):
                StructAssignment(run);
                break;
            case nameof(InlineArrayForEach):
                InlineArrayForEach(run);
                break;
            case nameof(NullableRead):
                NullableRead(run);
                break;
            case nameof(OptionalMemory):
                OptionalMemory(run);
                break;
            case nameof(NullableAssign):
                NullableAssign(run);
                break;
            case nameof(NullableCompound):
                NullableCompound(run);
                break;
            case nameof(NullableCoalesceAssign):
                NullableCoalesceAssign(run);
                break;
            case nameof(NullableStructValue):
                NullableStructValue(run);
                break;
            case nameof(NullableBag):
                NullableBag(run);
                break;
            default:
                throw new ArgumentException($"Unknown scenario '{name}'.", nameof(name));
        }
    }

    /// <summary>The array of thread <paramref name="k"/>: <c>[10k, 1, 2]</c>.</summary>
    private static int[] ArrayOf(int k) => [10 * k, 1, 2];

    /// <summary>Four structs with <c>B = k</c> and <c>A = [10k, 1, 2]</c>.</summary>
    public static PackedViewArray[] NewArrays() =>
        Enumerable.Range(0, 4).Select(static k => new PackedViewArray { B = (byte)k, A = ArrayOf(k) }).ToArray();

    /// <summary>Four structs that hold a pair, an optional pair, an optional int and an inline array.</summary>
    public static PackedViewValues[] NewValues()
    {
        var values = new PackedViewValues[4];
        for (var k = 0; k < values.Length; k++)
        {
            values[k].B = (byte)k;
            values[k].N = new PackedViewPair { X = 11 + 100 * k, Y = 12 };
            values[k].O = new PackedViewPair { X = 20 + k, Y = 30 + k };
            values[k].M = k == 1 ? null : 40 + k;
            values[k].Arr[0] = 10 * k;
            values[k].Arr[1] = 1;
            values[k].Arr[2] = 2;
        }

        return values;
    }

    private static int[] Out(int length = 4) => Enumerable.Repeat(-1, length).ToArray();

    internal static void ElementAndLength(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchElementAndLengthKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    private static PackedViewVolatileArray[] NewVolatileArrays()
    {
        var p = new PackedViewVolatileArray[Threads];
        for (int i = 0; i < p.Length; i++)
        {
            p[i].A = [i * 10, 1, 2];
        }

        return p;
    }

    internal static void VolatileArrayArgument(Action<Action> run)
    {
        var p = NewVolatileArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchVolatileArrayArgumentKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void VolatileArray(Action<Action> run)
    {
        var p = NewVolatileArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchVolatileArrayKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
        Assert.Equal([[0, 100, 2], [10, 101, 2], [20, 102, 2], [30, 103, 2]], p.Select(static e => e.A));
    }

    internal static void ElementWrite(Action<Action> run)
    {
        var p = NewArrays();
        run(() => PackedViewFieldKernels.LaunchElementWriteKernel(p, Out(), blockDimX: Threads));
        Assert.Equal([[0, 100, 2], [10, 101, 2], [20, 102, 2], [30, 103, 2]], p.Select(static e => e.A));
    }

    internal static void ElementRef(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchElementRefKernel(p, o, blockDimX: Threads));
        Assert.Equal([9, 9, 9, 9], o);
        Assert.Equal([[0, 1, 9], [10, 1, 9], [20, 1, 9], [30, 1, 9]], p.Select(static e => e.A));
    }

    internal static void SegmentElementWrite(Action<Action> run)
    {
        var arrays = Enumerable.Range(0, 4).Select(ArrayOf).ToArray();
        var p = arrays.Select(static a => new PackedViewSegment { S = new ArraySegment<int>(a) }).ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchSegmentElementWriteKernel(p, o, blockDimX: Threads));
        Assert.Equal([103, 104, 105, 106], o);
        Assert.Equal([100, 101, 102, 103], arrays.Select(static a => a[0]));
    }

    internal static void ForEach(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchForEachKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void LocalCopy(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchLocalCopyKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void ValueParameter(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchValueParameterKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void InParameter(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchInParameterKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void RefParameter(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchRefParameterKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void MemberFunction(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchMemberFunctionKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void Nested(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4)
            .Select(static k => new PackedViewNest
            {
                B = (byte)k,
                In = new PackedViewInner { Tag = k, A = ArrayOf(k) }
            })
            .ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchNestedKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void Segment(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4)
            .Select(static k => new PackedViewSegment { S = new ArraySegment<int>(ArrayOf(k)) })
            .ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchSegmentKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void Memory(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4)
            .Select(static k => new PackedViewMemory { M = ArrayOf(k) })
            .ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchMemoryKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void ImmutableArray(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4)
            .Select(static k => new PackedViewImmutable { A = [.. ArrayOf(k)] })
            .ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchImmutableArrayKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void Argument(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchArgumentKernel(p, o, blockDimX: Threads));
        Assert.Equal([0, 10, 20, 30], o);
    }

    internal static void SpanConversion(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchSpanConversionKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void AsSpan(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchAsSpanKernel(p, o, blockDimX: Threads));
        Assert.Equal([2, 2, 2, 2], o);
    }

    internal static void KernelParameter(Action<Action> run)
    {
        var holder = new PackedViewArray { B = 1, A = [5, 6, 7] };
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchKernelParameterKernel(holder, o, blockDimX: Threads));
        Assert.Equal([8, 8, 8, 8], o);
    }

    internal static void ObjectCreation(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchObjectCreationKernel(p, o, blockDimX: Threads));
        Assert.Equal([0, 10, 20, 30], o);
    }

    internal static void FusedSourceInParameter(Action<Action> run)
    {
        var p = NewArrays();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchFusedSourceInParameterKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    // A write goes to the field: a copy would leave p unchanged and read the old array (10k + 3000)
    internal static void FieldAssignment(Action<Action> run)
    {
        var p = NewArrays();
        var q = Enumerable.Range(0, 4).Select(static k => new PackedViewArray { A = [100 + k, 7] }).ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchFieldAssignmentKernel(p, q, o, blockDimX: Threads));
        Assert.Equal([2100, 2101, 2102, 2103], o);
        Assert.Equal([[100, 7], [101, 7], [102, 7], [103, 7]], p.Select(static e => e.A));
    }

    internal static void PackFour(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4).Select(static k => new PackedViewPackFour { I = k, A = ArrayOf(k) }).ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchPackFourKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void PackEight(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4).Select(static k => new PackedViewPackEight { L = k, A = ArrayOf(k) }).ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchPackEightKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void EmptyArray(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4).Select(static k => new PackedViewArray { B = (byte)k, A = [] }).ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchEmptyArrayKernel(p, o, blockDimX: Threads));
        Assert.Equal([0, 0, 0, 0], o);
    }

    internal static void StructValue(Action<Action> run)
    {
        var d = NewValues();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchStructValueKernel(d, o, blockDimX: Threads));
        Assert.Equal([23, 123, 223, 323], o);
    }

    internal static void StructArgument(Action<Action> run)
    {
        var d = NewValues();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchStructArgumentKernel(d, o, blockDimX: Threads));
        Assert.Equal([23, 123, 223, 323], o);
    }

    internal static void StructField(Action<Action> run)
    {
        var d = NewValues();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchStructFieldKernel(d, o, blockDimX: Threads));
        Assert.Equal([24, 124, 224, 324], o);
        Assert.Equal([12, 112, 212, 312], d.Select(static e => e.N.X));
    }

    // The target of the assignment is the field, and the struct read before it is the old value
    internal static void StructAssignment(Action<Action> run)
    {
        var d = NewValues();
        var q = Enumerable.Range(0, 4)
            .Select(static k => new PackedViewValues { N = new PackedViewPair { X = 7 + k, Y = 8 } })
            .ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchStructAssignmentKernel(d, q, o, blockDimX: Threads));
        Assert.Equal([1107, 11108, 21109, 31110], o);
        Assert.Equal([7, 8, 9, 10], d.Select(static e => e.N.X));
    }

    internal static void InlineArrayForEach(Action<Action> run)
    {
        var d = NewValues();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchInlineArrayForEachKernel(d, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    internal static void NullableRead(Action<Action> run)
    {
        var d = NewValues();
        var o = Out(16);
        run(() => PackedViewFieldKernels.LaunchNullableReadKernel(d, o, blockDimX: Threads));
        // k = 1 has no M: -1, the default 3, 0 + 1 and the pair
        Assert.Equal(
            [40, 40, 41, 20 + 30, -1, 3, 1, 21 + 31, 42, 42, 43, 22 + 32, 43, 43, 44, 23 + 33],
            o);
    }

    // A conversion of a null array to Memory<int>? is a value (an empty memory), so the empty one is cast explicitly
    internal static void OptionalMemory(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4)
            .Select(static k => new PackedViewOptionalMemory { M = k == 2 ? (Memory<int>?)null : ArrayOf(k) })
            .ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchOptionalMemoryKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, -1, 33], o);
    }

    internal static void NullableAssign(Action<Action> run)
    {
        var d = NewValues();
        var o = Out(8);
        run(() => PackedViewFieldKernels.LaunchNullableAssignKernel(d, o, blockDimX: Threads));
        Assert.Equal([5, 0, 5, 1, 5, 1, 5, 1], o);
        Assert.Equal([null, 5, 5, 5], d.Select(static e => e.M));
    }

    internal static void NullableCompound(Action<Action> run)
    {
        var d = NewValues();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchNullableCompoundKernel(d, o, blockDimX: Threads));
        Assert.Equal([7, 7, 7, 7], o);
        Assert.Equal([7, 7, 7, 7], d.Select(static e => e.M));
    }

    // The members of threads 0 and 1 start empty and get 8; the others keep their value
    internal static void NullableCoalesceAssign(Action<Action> run)
    {
        var d = NewValues();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchNullableCoalesceAssignKernel(d, o, blockDimX: Threads));
        Assert.Equal([8, 8, 42, 43], o);
        Assert.Equal([8, 8, 42, 43], d.Select(static e => e.M));
    }

    // The pair of thread k is (20 + k, 30 + k), read as a whole from the Value of the nullable
    internal static void NullableStructValue(Action<Action> run)
    {
        var d = NewValues();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchNullableStructValueKernel(d, o, blockDimX: Threads));
        Assert.Equal([2030, 2131, 2232, 2333], o);
    }

    // The array of the bag lies in the Value of a nullable that lies at offset 1
    internal static void NullableBag(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4)
            .Select(static k => new PackedViewBagHolder
            {
                B = (byte)k,
                Bag = new PackedViewBag { Tag = k, Data = ArrayOf(k) }
            })
            .ToArray();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchNullableBagKernel(p, o, blockDimX: Threads));
        Assert.Equal([3, 13, 23, 33], o);
    }

    // C# iterates an inline array over the variable: the first element is the one that was there, the next two are 100.
    // Not one of Names: the managed fallback reads the collection through a load that returns a copy and gives
    // [3, 13, 23, 33], which is not the C# result
    internal static void InlineArrayForEachWrite(Action<Action> run)
    {
        var d = NewValues();
        var o = Out();
        run(() => PackedViewFieldKernels.LaunchInlineArrayForEachWriteKernel(d, o, blockDimX: Threads));
        Assert.Equal([200, 210, 220, 230], o);
    }
}
