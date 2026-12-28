#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// The kernels of <see cref="PackedArrayElementKernels"/> with the values C# computes: each scenario launches its
/// kernel through the runner it is given (the build's own path, or the managed fallback) and checks the result. The
/// expected values are written out, so that a path that agrees with a wrong oracle still fails.
/// </summary>
internal static class PackedArrayElementScenarios
{
    private const uint Threads = 4;

    /// <summary>The names of the common forms.</summary>
    public static TheoryData<string> Names =>
    [
        nameof(Update),
        nameof(Deconstruction),
        nameof(ReferenceArgument),
        nameof(Atomic),
        nameof(RefParameter),
        nameof(RefLocal),
        nameof(Local),
    ];

    /// <summary>The names of the boundary forms: a replaced array field, a nested struct and <c>Pack = 4</c>.</summary>
    public static TheoryData<string> BoundaryNames =>
    [
        nameof(ReplacedByTheValue),
        nameof(ReplacedByTheIndex),
        nameof(Nested),
        nameof(PackFour),
    ];

    /// <summary>Runs the scenario <paramref name="name"/>, launching its kernel with <paramref name="run"/>.</summary>
    public static void Run(string name, Action<Action> run)
    {
        Action<Action<Action>> scenario = name switch
        {
            nameof(Update) => Update,
            nameof(Deconstruction) => Deconstruction,
            nameof(ReplacedByTheValue) => ReplacedByTheValue,
            nameof(ReplacedByTheIndex) => ReplacedByTheIndex,
            nameof(ReferenceArgument) => ReferenceArgument,
            nameof(Atomic) => Atomic,
            nameof(RefParameter) => RefParameter,
            nameof(RefLocal) => RefLocal,
            nameof(Local) => Local,
            nameof(Nested) => Nested,
            nameof(PackFour) => PackFour,
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown scenario.")
        };
        scenario(run);
    }

    // p[k].A is [10k, 1, 2]
    private static int[][] ArraysOf(PackedViewArray[] p) => p.Select(static x => x.A).ToArray();

    // q[k].A is [k + 50, k + 60, k + 70]
    private static PackedViewArray[] NewReplacements() =>
        Enumerable.Range(0, 4)
            .Select(static k => new PackedViewArray { B = 9, A = [k + 50, k + 60, k + 70] })
            .ToArray();

    internal static void Update(Action<Action> run)
    {
        var p = PackedViewFieldScenarios.NewArrays();
        var o = new int[Threads];

        run(() => PackedArrayElementKernels.LaunchUpdateKernel(p, o, blockDimX: Threads));

        Assert.Equal([207, 207, 207, 207], o);
        Assert.Equal([[100, 7, 3], [111, 7, 3], [122, 7, 3], [133, 7, 3]], ArraysOf(p));
    }

    internal static void Deconstruction(Action<Action> run)
    {
        var p = PackedViewFieldScenarios.NewArrays();

        run(() => PackedArrayElementKernels.LaunchDeconstructionKernel(p, new int[Threads], blockDimX: Threads));

        Assert.Equal([[1, 0, 2], [1, 10, 2], [1, 20, 2], [1, 30, 2]], ArraysOf(p));
    }

    // The kernel put the arrays of expected into the fields of actual: the same arrays, not equal copies
    private static void AssertSameArrays(PackedViewArray[] expected, PackedViewArray[] actual)
    {
        for (var k = 0; k < expected.Length; k++)
        {
            Assert.Same(expected[k].A, actual[k].A);
        }
    }

    internal static void ReplacedByTheValue(Action<Action> run)
    {
        var p = PackedViewFieldScenarios.NewArrays();
        var q = NewReplacements();
        var found = ArraysOf(p);
        var o = new int[Threads];

        run(() => PackedArrayElementKernels.LaunchReplacedByTheValueKernel(p, q, o, blockDimX: Threads));

        Assert.Equal([50, 51, 52, 53], o);
        Assert.Equal([[7, 1, 2], [17, 1, 2], [27, 1, 2], [37, 1, 2]], found);
        Assert.Equal([[50, 60, 70], [51, 61, 71], [52, 62, 72], [53, 63, 73]], ArraysOf(q));
        AssertSameArrays(q, p);
    }

    internal static void ReplacedByTheIndex(Action<Action> run)
    {
        var p = PackedViewFieldScenarios.NewArrays();
        var q = NewReplacements();
        var found = ArraysOf(p);
        var o = new int[Threads];

        run(() => PackedArrayElementKernels.LaunchReplacedByTheIndexKernel(p, q, o, blockDimX: Threads));

        Assert.Equal([60, 61, 62, 63], o);
        Assert.Equal([[0, 5, 2], [10, 5, 2], [20, 5, 2], [30, 5, 2]], found);
        Assert.Equal([[50, 60, 70], [51, 61, 71], [52, 62, 72], [53, 63, 73]], ArraysOf(q));
        AssertSameArrays(q, p);
    }

    internal static void ReferenceArgument(Action<Action> run)
    {
        var p = PackedViewFieldScenarios.NewArrays();
        var o = new int[Threads];

        run(() => PackedArrayElementKernels.LaunchReferenceArgumentKernel(p, o, blockDimX: Threads));

        Assert.Equal([4, 4, 4, 4], o);
        Assert.Equal([[5, 8, 2], [15, 9, 2], [25, 10, 2], [35, 11, 2]], ArraysOf(p));
    }

    internal static void Atomic(Action<Action> run)
    {
        var p = PackedViewFieldScenarios.NewArrays();

        run(() => PackedArrayElementKernels.LaunchAtomicKernel(p, blockDimX: Threads));

        // 1 + 4 threads * 100 * 3
        Assert.Equal([[0, 1201, 2], [10, 1, 2], [20, 1, 2], [30, 1, 2]], ArraysOf(p));
    }

    internal static void RefParameter(Action<Action> run)
    {
        var p = PackedViewFieldScenarios.NewArrays();

        run(() => PackedArrayElementKernels.LaunchRefParameterKernel(p, new int[Threads], blockDimX: Threads));

        Assert.Equal([[4, 5, 2], [10, 8, 2], [20, 5, 4], [4, 5, 2]], ArraysOf(p));
    }

    internal static void RefLocal(Action<Action> run)
    {
        var p = PackedViewFieldScenarios.NewArrays();
        var o = new int[Threads];

        run(() => PackedArrayElementKernels.LaunchRefLocalKernel(p, o, blockDimX: Threads));

        Assert.Equal([2, 2, 4, 2], o);
        Assert.Equal([[4, 5, 2], [10, 8, 2], [20, 5, 4], [4, 5, 2]], ArraysOf(p));
    }

    internal static void Local(Action<Action> run)
    {
        var p = PackedViewFieldScenarios.NewArrays();
        var o = new int[Threads];

        run(() => PackedArrayElementKernels.LaunchLocalKernel(p, o, blockDimX: Threads));

        Assert.Equal([4, 4, 4, 4], o);
        Assert.Equal([[4, 1, 2], [4, 2, 2], [4, 3, 2], [4, 4, 2]], ArraysOf(p));
    }

    internal static void Nested(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4)
            .Select(static k => new PackedViewNest { In = new PackedViewInner { Tag = k, A = [10 * k, 1, 2] } })
            .ToArray();

        run(() => PackedArrayElementKernels.LaunchNestedKernel(p, new int[Threads], blockDimX: Threads));

        Assert.Equal([[0, 7, 6], [10, 8, 7], [20, 9, 8], [30, 10, 9]], p.Select(static x => x.In.A));
    }

    internal static void PackFour(Action<Action> run)
    {
        var p = Enumerable.Range(0, 4)
            .Select(static k => new PackedViewPackFour { I = k, A = [10 * k, 1, 2] })
            .ToArray();

        run(() => PackedArrayElementKernels.LaunchPackFourKernel(p, new int[Threads], blockDimX: Threads));

        Assert.Equal([[0, 7, 6], [10, 8, 7], [20, 9, 8], [30, 10, 9]], p.Select(static x => x.A));
    }
}
