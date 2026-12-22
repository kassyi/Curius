#nullable enable
using System;
using System.Collections.Generic;
using K = Kassyi.Curius.Tests.Shared.Differential.SplitOperandOrderTargetDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The targets of a deconstruction before a split point in the value or in a later target, on the CPU paths and CUDA:
/// C# evaluates the array and the index of an element target before the value, whatever the value writes. The
/// reference is the C# of each lane with the shuffle replaced by what it returns: a shuffle that reads the calling
/// lane (or a constant) returns its own value.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.Boundary)]
public class SplitOperandOrderTargetDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        // The element of the old array gets the 5, the log keeps its 0
        ["ArrayDeconstructionTarget"] = LogAndResult(nameof(K.ArrayDeconstructionTargetKernel),
            static (l, r, c) => K.LaunchArrayDeconstructionTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["ArrayDeconstructionTargetWithMask"] = LogAndResult(nameof(K.ArrayDeconstructionTargetWithMaskKernel),
            static (l, r, c) => K.LaunchArrayDeconstructionTargetWithMaskKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX)),
        ["IndexDeconstructionTarget"] = IndexResult(nameof(K.IndexDeconstructionTargetKernel),
            static (r, c) => K.LaunchIndexDeconstructionTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["IndexDeconstructionTargetWithMask"] = IndexResult(nameof(K.IndexDeconstructionTargetWithMaskKernel),
            static (r, c) => K.LaunchIndexDeconstructionTargetWithMaskKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX)),
        ["OwnIndexWritesArrayTarget"] = LogAndResult(nameof(K.OwnIndexWritesArrayTargetKernel),
            static (l, r, c) => K.LaunchOwnIndexWritesArrayTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["OwnIndexWritesArrayTargetWithMask"] = LogAndResult(nameof(K.OwnIndexWritesArrayTargetWithMaskKernel),
            static (l, r, c) => K.LaunchOwnIndexWritesArrayTargetWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["OwnIndexSplitsTarget"] = LogAndResult(nameof(K.OwnIndexSplitsTargetKernel),
            static (l, r, c) => K.LaunchOwnIndexSplitsTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["OwnIndexSplitsTargetWithMask"] = LogAndResult(nameof(K.OwnIndexSplitsTargetWithMaskKernel),
            static (l, r, c) => K.LaunchOwnIndexSplitsTargetWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["InnerIndexWritesOuterTarget"] = LogAndResult(nameof(K.InnerIndexWritesOuterTargetKernel),
            static (l, r, c) => K.LaunchInnerIndexWritesOuterTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["InnerIndexWritesOuterTargetWithMask"] = LogAndResult(nameof(K.InnerIndexWritesOuterTargetWithMaskKernel),
            static (l, r, c) => K.LaunchInnerIndexWritesOuterTargetWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["OuterIndexWritesInnerArrayTarget"] = LogAndResult(nameof(K.OuterIndexWritesInnerArrayTargetKernel),
            static (l, r, c) => LaunchOnInlineArrays(l, r, (log, result) =>
                K.LaunchOuterIndexWritesInnerArrayTargetKernel(log, result, gridDimX: c.GridX,
                    blockDimX: c.BlockX))),
        ["OuterIndexWritesInnerArrayTargetWithMask"] = LogAndResult(nameof(K.OuterIndexWritesInnerArrayTargetWithMaskKernel),
            static (l, r, c) => LaunchOnInlineArrays(l, r, (log, result) =>
                K.LaunchOuterIndexWritesInnerArrayTargetWithMaskKernel(log, result, gridDimX: c.GridX,
                    blockDimX: c.BlockX))),
        ["LaterTargetSplit"] = LaterTargetResult(nameof(K.LaterTargetSplitKernel),
            static (a, b, r, c) => K.LaunchLaterTargetSplitKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["LaterTargetSplitWithMask"] = LaterTargetResult(nameof(K.LaterTargetSplitWithMaskKernel),
            static (a, b, r, c) => K.LaunchLaterTargetSplitWithMaskKernel(a, b, r, gridDimX: c.GridX,
                blockDimX: c.BlockX)),
        ["LocalTargets"] = new(CaseName(nameof(K.LocalTargetsKernel)))
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers().Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = static (b, s) => K.LaunchLocalTargetsKernel(b.Get<int>("result"), gridDimX: s.GridX,
                blockDimX: s.BlockX),
            Reference = static (b, shape) =>
            {
                for (var t = 0; t < shape.Rows; t++)
                {
                    b.Get<int>("result")[t] = t * 10 + 2;
                }
            },
        },
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void Kernel_DeconstructionTargetsBeforeASplit_AreEvaluatedBeforeTheValue(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static string CaseName(string kernel) => $"{nameof(SplitOperandOrderTargetDifferentialKernels)}.{kernel}";

    // Launches on arrays of inline arrays and reads the element 1 of each, the one the kernel stores into
    private static void LaunchOnInlineArrays(int[] log, int[] result, Action<AliasInline4[], AliasInline4[]> launch)
    {
        var logRows = new AliasInline4[log.Length];
        var resultRows = new AliasInline4[result.Length];
        launch(logRows, resultRows);
        for (var t = 0; t < log.Length; t++)
        {
            log[t] = logRows[t][1];
            result[t] = resultRows[t][1];
        }
    }

    // result[t] gets the 5, the log keeps its 0
    private static DifferentialCase LogAndResult(string kernel, Action<int[], int[], LaunchShape> launch) =>
        new(CaseName(kernel))
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers()
                .Out<int>("log", shape.Rows, OutputPolicy.Exact)
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (b, shape) => launch(b.Get<int>("log"), b.Get<int>("result"), shape),
            Reference = static (b, shape) =>
            {
                for (var t = 0; t < shape.Rows; t++)
                {
                    b.Get<int>("log")[t] = 0;
                    b.Get<int>("result")[t] = 5;
                }
            },
        };

    // result[t] gets the 5, result[t + 32] keeps its 0
    private static DifferentialCase IndexResult(string kernel, Action<int[], LaunchShape> launch) =>
        new(CaseName(kernel))
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, _) => new DiffBuffers().Out<int>("result", 2 * Rows, OutputPolicy.Exact),
            Launch = (b, shape) => launch(b.Get<int>("result"), shape),
            Reference = static (b, shape) =>
            {
                for (var t = 0; t < shape.Rows; t++)
                {
                    b.Get<int>("result")[t] = 5;
                    b.Get<int>("result")[t + Rows] = 0;
                }
            },
        };

    // a[t] and b[t] get the 1 and the 2 of each lane, and the result of a lane is its i + 1
    private static DifferentialCase LaterTargetResult(string kernel,
        Action<int[], int[], int[], LaunchShape> launch) =>
        new(CaseName(kernel))
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers()
                .Out<int>("a", 2 * Rows, OutputPolicy.Exact)
                .Out<int>("b", 2 * Rows, OutputPolicy.Exact)
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (b, shape) => launch(b.Get<int>("a"), b.Get<int>("b"), b.Get<int>("result"), shape),
            Reference = static (b, shape) =>
            {
                for (var t = 0; t < shape.Rows; t++)
                {
                    b.Get<int>("a")[t] = 1;
                    b.Get<int>("b")[t] = 2;
                    b.Get<int>("result")[t] = t + 1;
                }
            },
        };
}
