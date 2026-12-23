#nullable enable
using System;
using System.Collections.Generic;
using K = Kassyi.Curius.Tests.Shared.Differential.SpanReceiverDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A member call on a span that an argument reassigns, on the CPU paths and CUDA: C# reads the receiver variable after
/// the arguments, but takes a value receiver (a conditional expression) and an array before them.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class SpanReceiverDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    // The cases by the name of the test: a kernel and whether the call writes the log (the variable) or the result
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["LocalSpan"] = Case(nameof(K.LocalReceiverKernel),
            static (l, r, c) => K.LaunchLocalReceiverKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), true),
        ["ParameterSpan"] = Case(nameof(K.ParameterReceiverKernel),
            static (l, r, c) => K.LaunchParameterReceiverKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), true),
        ["ParenthesizedLocal"] = Case(nameof(K.ParenthesizedLocalReceiverKernel),
            static (l, r, c) => K.LaunchParenthesizedLocalReceiverKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            true),
        ["RefConditional"] = Case(nameof(K.RefConditionalReceiverKernel),
            static (l, r, c) => K.LaunchRefConditionalReceiverKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            true),
        ["RefConditionalWrittenSelector"] = Case(nameof(K.RefConditionalWrittenSelectorReceiverKernel),
            static (l, r, c) => K.LaunchRefConditionalWrittenSelectorReceiverKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX), true),

        // The value taken before the argument: the result is written
        ["ConditionalValue"] = Case(nameof(K.ConditionalValueReceiverKernel),
            static (l, r, c) => K.LaunchConditionalValueReceiverKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            false),
        ["ArrayOfAnExtension"] = Case(nameof(K.ArrayReceiverKernel),
            static (l, r, c) => K.LaunchArrayReceiverKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX), false),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_SpanMemberCallWithAReassigningArgument_ReadsTheReceiverAsCSharpDoes(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static DifferentialCase Case(string kernel, Action<int[], int[], LaunchShape> launch, bool writesLog)
    {
        return new DifferentialCase($"{nameof(SpanReceiverDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers()
                .Out<int>("log", shape.Rows, OutputPolicy.Exact)
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("log"), buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) =>
            {
                Array.Fill(buffers.Get<int>(writesLog ? "log" : "result"), 5, 0, shape.Rows);
                Array.Fill(buffers.Get<int>(writesLog ? "result" : "log"), 0, 0, shape.Rows);
            },
        };
    }
}
