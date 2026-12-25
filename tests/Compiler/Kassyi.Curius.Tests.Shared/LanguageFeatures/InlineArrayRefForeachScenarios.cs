#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.LanguageFeatures;

/// <summary>
/// The kernels of <see cref="InlineArrayRefForeachKernels"/> with the values C# gives, launched through the runner of
/// the caller (the build's own path, or the managed fallback).
/// </summary>
internal static class InlineArrayRefForeachScenarios
{
    private const uint Threads = 4;

    /// <summary>The names of the kernels.</summary>
    public static TheoryData<string> Kernels =>
    [
        nameof(InlineArrayRefForeachKernels.ArrayElementKernel),
        nameof(InlineArrayRefForeachKernels.RefLocalKernel),
        nameof(InlineArrayRefForeachKernels.SpanElementKernel),
        nameof(InlineArrayRefForeachKernels.PointerKernel),
        nameof(InlineArrayRefForeachKernels.RefParameterKernel),
        nameof(InlineArrayRefForeachKernels.OwnFieldKernel),
        nameof(InlineArrayRefForeachKernels.ArrayElementReadOnlyKernel),
        nameof(InlineArrayRefForeachKernels.ReadOnlyRefLocalKernel),
        nameof(InlineArrayRefForeachKernels.RefLocalOfCellsKernel),
        nameof(InlineArrayRefForeachKernels.ReadOnlySpanElementKernel),
        nameof(InlineArrayRefForeachKernels.PointerIndirectionKernel),
        nameof(InlineArrayRefForeachKernels.PointerElementKernel),
        nameof(InlineArrayRefForeachKernels.InParameterKernel),
        nameof(InlineArrayRefForeachKernels.FieldOfThisKernel),
        nameof(InlineArrayRefForeachKernels.LocalFunctionKernel),
        nameof(InlineArrayRefForeachKernels.BarrierBetweenLoopsKernel),
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
        nameof(InlineArrayRefForeachKernels.BarrierInLoopKernel),
        nameof(InlineArrayRefForeachKernels.ReadOnlyBarrierInLoopKernel),
#endif
    ];

    /// <summary>Launches <paramref name="kernel"/> with <paramref name="run"/> and checks the elements it wrote.</summary>
    public static void Run(string kernel, Action<Action> run)
    {
        var blocks = Enumerable.Range(0, (int)Threads).Select(static k => NewBlock(k)).ToArray();
        var output = new int[Threads];

        run(() => Launch(kernel, blocks, output));

        Assert.Equal(ReadsTheNeighbor(kernel) ? [121314, 232425, 343536, 10203] : [10203, 121314, 232425, 343536], output);
        Assert.Equal(
            WritesNothing(kernel)
                ? ["-1:0,1,2", "-1:10,11,12", "-1:20,21,22", "-1:30,31,32"]
                : ["-1:1,2,3", "-1:12,13,14", "-1:23,24,25", "-1:34,35,36"],
            blocks.Select(static b => $"{b.Tag}:{b.Cells[0]},{b.Cells[1]},{b.Cells[2]}"));
    }

    private static bool WritesNothing(string kernel) =>
        kernel is nameof(InlineArrayRefForeachKernels.ArrayElementReadOnlyKernel)
            or nameof(InlineArrayRefForeachKernels.ReadOnlyRefLocalKernel)
            or nameof(InlineArrayRefForeachKernels.ReadOnlySpanElementKernel)
            or nameof(InlineArrayRefForeachKernels.InParameterKernel);

    private static bool ReadsTheNeighbor(string kernel) =>
        kernel is nameof(InlineArrayRefForeachKernels.BarrierBetweenLoopsKernel) or "ReadOnlyBarrierInLoopKernel";

    private static void Launch(string kernel, ForeachBlock[] blocks, int[] output)
    {
        switch (kernel)
        {
            case nameof(InlineArrayRefForeachKernels.ArrayElementKernel):
                InlineArrayRefForeachKernels.LaunchArrayElementKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.RefLocalKernel):
                InlineArrayRefForeachKernels.LaunchRefLocalKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.SpanElementKernel):
                InlineArrayRefForeachKernels.LaunchSpanElementKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.PointerKernel):
                InlineArrayRefForeachKernels.LaunchPointerKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.RefParameterKernel):
                InlineArrayRefForeachKernels.LaunchRefParameterKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.OwnFieldKernel):
                InlineArrayRefForeachKernels.LaunchOwnFieldKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.ArrayElementReadOnlyKernel):
                InlineArrayRefForeachKernels.LaunchArrayElementReadOnlyKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.ReadOnlyRefLocalKernel):
                InlineArrayRefForeachKernels.LaunchReadOnlyRefLocalKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.RefLocalOfCellsKernel):
                InlineArrayRefForeachKernels.LaunchRefLocalOfCellsKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.ReadOnlySpanElementKernel):
                InlineArrayRefForeachKernels.LaunchReadOnlySpanElementKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.PointerIndirectionKernel):
                InlineArrayRefForeachKernels.LaunchPointerIndirectionKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.PointerElementKernel):
                InlineArrayRefForeachKernels.LaunchPointerElementKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.InParameterKernel):
                InlineArrayRefForeachKernels.LaunchInParameterKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.FieldOfThisKernel):
                InlineArrayRefForeachKernels.LaunchFieldOfThisKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.LocalFunctionKernel):
                InlineArrayRefForeachKernels.LaunchLocalFunctionKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.BarrierBetweenLoopsKernel):
                InlineArrayRefForeachKernels.LaunchBarrierBetweenLoopsKernel(blocks, output, blockDimX: Threads);
                break;
#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
            case nameof(InlineArrayRefForeachKernels.BarrierInLoopKernel):
                InlineArrayRefForeachKernels.LaunchBarrierInLoopKernel(blocks, output, blockDimX: Threads);
                break;
            case nameof(InlineArrayRefForeachKernels.ReadOnlyBarrierInLoopKernel):
                InlineArrayRefForeachKernels.LaunchReadOnlyBarrierInLoopKernel(blocks, output, blockDimX: Threads);
                break;
#endif
            default:
                throw new ArgumentOutOfRangeException(nameof(kernel), kernel, "no such kernel");
        }
    }

    private static ForeachBlock NewBlock(int k)
    {
        var block = new ForeachBlock { Tag = -1 };
        for (var i = 0; i < 3; i++)
        {
            block.Cells[i] = k * 10 + i;
        }

        return block;
    }
}
