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
            static (l, r, c) =>
                K.LaunchOwnIndexWritesArrayTargetWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["OwnIndexSplitsTarget"] = LogAndResult(nameof(K.OwnIndexSplitsTargetKernel),
            static (l, r, c) => K.LaunchOwnIndexSplitsTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["OwnIndexSplitsTargetWithMask"] = LogAndResult(nameof(K.OwnIndexSplitsTargetWithMaskKernel),
            static (l, r, c) =>
                K.LaunchOwnIndexSplitsTargetWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["InnerIndexWritesOuterTarget"] = LogAndResult(nameof(K.InnerIndexWritesOuterTargetKernel),
            static (l, r, c) =>
                K.LaunchInnerIndexWritesOuterTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["InnerIndexWritesOuterTargetWithMask"] = LogAndResult(nameof(K.InnerIndexWritesOuterTargetWithMaskKernel),
            static (l, r, c) =>
                K.LaunchInnerIndexWritesOuterTargetWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["OuterIndexWritesInnerArrayTarget"] = LogAndResult(nameof(K.OuterIndexWritesInnerArrayTargetKernel),
            static (l, r, c) => LaunchOnInlineArrays(l, r, (log, result) =>
                K.LaunchOuterIndexWritesInnerArrayTargetKernel(log, result, gridDimX: c.GridX,
                    blockDimX: c.BlockX))),
        ["OuterIndexWritesInnerArrayTargetWithMask"] = LogAndResult(
            nameof(K.OuterIndexWritesInnerArrayTargetWithMaskKernel),
            static (l, r, c) => LaunchOnInlineArrays(l, r, (log, result) =>
                K.LaunchOuterIndexWritesInnerArrayTargetWithMaskKernel(log, result, gridDimX: c.GridX,
                    blockDimX: c.BlockX))),
        ["LaterTargetSplit"] = LaterTargetResult(nameof(K.LaterTargetSplitKernel),
            static (a, b, r, c) => K.LaunchLaterTargetSplitKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["LaterTargetSplitWithMask"] = LaterTargetResult(nameof(K.LaterTargetSplitWithMaskKernel),
            static (a, b, r, c) => K.LaunchLaterTargetSplitWithMaskKernel(a, b, r, gridDimX: c.GridX,
                blockDimX: c.BlockX)),
        ["RefCallBeforeLaterSplit"] = RefTargetResult(nameof(K.RefCallBeforeLaterSplitKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchRefCallBeforeLaterSplitKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefCallBeforeLaterSplitWithMask"] = RefTargetResult(nameof(K.RefCallBeforeLaterSplitWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchRefCallBeforeLaterSplitWithMaskKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefCallBeforePlainAndSplitTargets"] = RefTargetResult(nameof(K.RefCallBeforePlainAndSplitTargetsKernel), 3, 7,
            static (a, b, r, c) =>
                K.LaunchRefCallBeforePlainAndSplitTargetsKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefCallBeforePlainAndSplitTargetsWithMask"] = RefTargetResult(
            nameof(K.RefCallBeforePlainAndSplitTargetsWithMaskKernel), 3, 7,
            static (a, b, r, c) =>
                K.LaunchRefCallBeforePlainAndSplitTargetsWithMaskKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefConditionalBeforeLaterSplit"] = RefTargetResult(nameof(K.RefConditionalBeforeLaterSplitKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchRefConditionalBeforeLaterSplitKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefConditionalBeforeLaterSplitWithMask"] = RefTargetResult(
            nameof(K.RefConditionalBeforeLaterSplitWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchRefConditionalBeforeLaterSplitWithMaskKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefCallBeforeLaterBarrier"] = RefTargetResult(nameof(K.RefCallBeforeLaterBarrierKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchRefCallBeforeLaterBarrierKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefCallBeforeLaterBarrierWithMask"] = RefTargetResult(nameof(K.RefCallBeforeLaterBarrierWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchRefCallBeforeLaterBarrierWithMaskKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefCallAfterElementBeforeLaterSplit"] = RefTargetResult(
            nameof(K.RefCallAfterElementBeforeLaterSplitKernel), 2, 3,
            static (a, b, r, c) =>
                K.LaunchRefCallAfterElementBeforeLaterSplitKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefCallAfterElementBeforeLaterSplitWithMask"] = RefTargetResult(
            nameof(K.RefCallAfterElementBeforeLaterSplitWithMaskKernel), 2, 3,
            static (a, b, r, c) =>
                K.LaunchRefCallAfterElementBeforeLaterSplitWithMaskKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["RefCallFieldBeforeLaterSplit"] = RefTargetResult(nameof(K.RefCallFieldBeforeLaterSplitKernel), 3, 0,
            static (a, b, r, c) => LaunchOnCells(a, cells =>
                K.LaunchRefCallFieldBeforeLaterSplitKernel(cells, b, r, gridDimX: c.GridX, blockDimX: c.BlockX))),
        ["RefCallFieldBeforeLaterSplitWithMask"] = RefTargetResult(
            nameof(K.RefCallFieldBeforeLaterSplitWithMaskKernel), 3, 0,
            static (a, b, r, c) => LaunchOnCells(a, cells =>
                K.LaunchRefCallFieldBeforeLaterSplitWithMaskKernel(cells, b, r, gridDimX: c.GridX,
                    blockDimX: c.BlockX))),
        ["NullForgivingElementBeforeLaterTarget"] = RefTargetResult(
            nameof(K.NullForgivingElementBeforeLaterTargetKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingElementBeforeLaterTargetKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingElementBeforeLaterTargetWithMask"] = RefTargetResult(
            nameof(K.NullForgivingElementBeforeLaterTargetWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingElementBeforeLaterTargetWithMaskKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["ParenthesizedNullForgivingElementBeforeLaterTarget"] = RefTargetResult(
            nameof(K.ParenthesizedNullForgivingElementBeforeLaterTargetKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchParenthesizedNullForgivingElementBeforeLaterTargetKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["ParenthesizedNullForgivingElementBeforeLaterTargetWithMask"] = RefTargetResult(
            nameof(K.ParenthesizedNullForgivingElementBeforeLaterTargetWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchParenthesizedNullForgivingElementBeforeLaterTargetWithMaskKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingElementBeforeValueWrite"] = RefTargetResult(
            nameof(K.NullForgivingElementBeforeValueWriteKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingElementBeforeValueWriteKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingElementBeforeValueWriteWithMask"] = RefTargetResult(
            nameof(K.NullForgivingElementBeforeValueWriteWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingElementBeforeValueWriteWithMaskKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingElementBeforeLaterSplit"] = RefTargetResult(
            nameof(K.NullForgivingElementBeforeLaterSplitKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingElementBeforeLaterSplitKernel(a, b, r, gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingElementBeforeLaterSplitWithMask"] = RefTargetResult(
            nameof(K.NullForgivingElementBeforeLaterSplitWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingElementBeforeLaterSplitWithMaskKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingRefArgumentBeforeSplit"] = RefTargetResult(
            nameof(K.NullForgivingRefArgumentBeforeSplitKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingRefArgumentBeforeSplitKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingRefArgumentBeforeSplitWithMask"] = RefTargetResult(
            nameof(K.NullForgivingRefArgumentBeforeSplitWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingRefArgumentBeforeSplitWithMaskKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingRefArgumentOfSuspendingCall"] = RefTargetResult(
            nameof(K.NullForgivingRefArgumentOfSuspendingCallKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingRefArgumentOfSuspendingCallKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingRefArgumentOfSuspendingCallWithMask"] = RefTargetResult(
            nameof(K.NullForgivingRefArgumentOfSuspendingCallWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingRefArgumentOfSuspendingCallWithMaskKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingInArgumentOfSuspendingCall"] = RefTargetResult(
            nameof(K.NullForgivingInArgumentOfSuspendingCallKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingInArgumentOfSuspendingCallKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
        ["NullForgivingInArgumentOfSuspendingCallWithMask"] = RefTargetResult(
            nameof(K.NullForgivingInArgumentOfSuspendingCallWithMaskKernel), 3, 0,
            static (a, b, r, c) =>
                K.LaunchNullForgivingInArgumentOfSuspendingCallWithMaskKernel(a, b, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX)),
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

    // Launches on cells and reads the field of each into the array, the one the kernel stores into
    private static void LaunchOnCells(int[] a, Action<RefTargetCell[]> launch)
    {
        var cells = new RefTargetCell[a.Length];
        launch(cells);
        for (var t = 0; t < a.Length; t++)
        {
            a[t] = cells[t].F;
        }
    }

    // a[t] gets low and a[t + 32] gets high (0: not a target), b[t + 1] gets the 1 of lane t, and the result of a
    // lane is its i + 1. A later target evaluated before the reference would store into b[t] instead
    private static DifferentialCase RefTargetResult(string kernel, int low, int high,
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
            Reference = (b, shape) =>
            {
                for (var t = 0; t < shape.Rows; t++)
                {
                    b.Get<int>("a")[t] = low;
                    b.Get<int>("a")[t + Rows] = high;
                    b.Get<int>("b")[t + 1] = 1;
                    b.Get<int>("result")[t] = t + 1;
                }
            },
        };
}
