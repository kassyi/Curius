#if CURIUS_BOTH_STACKS || CURIUS_AUTO_STACKS
#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.SplitElementBindingStackDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A span element selected before a split point, on the CPU paths with both barrier models on stacks and on CUDA: C#
/// calls the span indexer where it selects the element, before the operands after it, so an operand that assigns the
/// span after the element is selected does not move the store. The reference is the C# of each thread with every
/// shuffle replaced by the value of the calling lane: the element of the result gets 5 and the log keeps 0, except
/// where the case says otherwise.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class SplitElementBindingStackDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    // The cases by the name of the test, each a kernel and the log and result of one thread of its C#
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["SpanLocal"] = LogAndResult(nameof(K.SpanLocalKernel),
            static (l, r, c) => K.LaunchSpanLocalKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0, 5),
        ["SpanLocalCompound"] = LogAndResult(nameof(K.SpanLocalCompoundKernel),
            static (l, r, c) => K.LaunchSpanLocalCompoundKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0, 5),
        ["RefSpanLocalVariableWritten"] = LogAndResult(nameof(K.RefSpanLocalVariableWrittenKernel),
            static (l, r, c) => K.LaunchRefSpanLocalVariableWrittenKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 0, 5),
        ["RefStructField"] = LogAndResult(nameof(K.RefStructFieldKernel),
            static (l, r, c) => K.LaunchRefStructFieldKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0, 5),
        ["FieldCompound"] = LogAndResult(nameof(K.FieldCompoundKernel),
            static (l, r, c) => K.LaunchFieldCompoundKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0, 5),
        ["FieldThroughRefLocal"] = LogAndResult(nameof(K.FieldThroughRefLocalKernel),
            static (l, r, c) => K.LaunchFieldThroughRefLocalKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0,
            5),
        ["Alias"] = LogAndResult(nameof(K.AliasKernel),
            static (l, r, c) => K.LaunchAliasKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0, 5),
        ["SpanElementRefArgument"] = LogAndResult(nameof(K.SpanElementRefArgumentKernel),
            static (l, r, c) => K.LaunchSpanElementRefArgumentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0,
            5),
        ["SplitInIndexAndValue"] = LogAndResult(nameof(K.SplitInIndexAndValueKernel),
            static (l, r, c) => K.LaunchSplitInIndexAndValueKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0,
            5),
        ["ValueReadsElementFirst"] = LogAndResult(nameof(K.ValueReadsElementFirstKernel),
            static (l, r, c) => K.LaunchValueReadsElementFirstKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0,
            5),

        // C# calls only the setter (2), with 7 + 5
        ["NonRefIndexerSetter"] = LogAndResult(nameof(K.NonRefIndexerSetterKernel),
            static (l, r, c) => K.LaunchNonRefIndexerSetterKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 2,
            12),

        // The receiver is a span a call makes, a value taken before the operands after it
        ["Slice"] = LogAndResult(nameof(K.SliceKernel),
            static (l, r, c) => K.LaunchSliceKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0, 5),
        ["SliceCompound"] = LogAndResult(nameof(K.SliceCompoundKernel),
            static (l, r, c) => K.LaunchSliceCompoundKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0, 5),

        // The element is bound by the source before the statement, or nothing after it assigns the span
        ["RefLocalToElementFirst"] = LogAndResult(nameof(K.RefLocalToElementFirstKernel),
            static (l, r, c) => K.LaunchRefLocalToElementFirstKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0,
            5),
        ["PlainSpanTarget"] = LogAndResult(nameof(K.PlainSpanTargetKernel),
            static (l, r, c) => K.LaunchPlainSpanTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 0, 5),

        // The index assigns the span before C# calls the indexer: the element is of the new span, the log
        ["SpanIndexOnly"] = LogAndResult(nameof(K.SpanIndexOnlyKernel),
            static (l, r, c) => K.LaunchSpanIndexOnlyKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), 5, 0),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_ElementSelectedBeforeASplit_IsTheOneStoredTo(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    // A kernel with the log of each thread and a result, one value each for every thread
    private static DifferentialCase LogAndResult(string kernel, Action<int[], int[], LaunchShape> launch, int log,
        int result)
    {
        return new DifferentialCase($"{nameof(SplitElementBindingStackDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers()
                .Out<int>("log", shape.Rows, OutputPolicy.Exact)
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("log"), buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) =>
            {
                Array.Fill(buffers.Get<int>("log"), log, 0, shape.Rows);
                Array.Fill(buffers.Get<int>("result"), result, 0, shape.Rows);
            },
        };
    }
}
#endif
