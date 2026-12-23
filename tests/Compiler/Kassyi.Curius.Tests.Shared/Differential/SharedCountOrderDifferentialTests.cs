#nullable enable
using System;
using System.Collections.Generic;
using K = Kassyi.Curius.Tests.Shared.Differential.SharedCountOrderDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The count of a <c>SharedMemory&lt;T&gt;</c> created inside an expression, on the CPU paths and CUDA: it is evaluated
/// where it stands, between the operands on its left and on its right.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class SharedCountOrderDifferentialTests
{
    private const int Rows = 32;
    private const uint SharedBytes = 1024;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["CountInArgument"] = Case(nameof(K.CountInArgumentKernel),
            static (r, c) => K.LaunchCountInArgumentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX,
                sharedMemBytes: SharedBytes),
            443),
        ["ConstantCountInArgument"] = Case(nameof(K.ConstantCountInArgumentKernel),
            static (r, c) => K.LaunchConstantCountInArgumentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 442),
        ["TwoCountsInArguments"] = Case(nameof(K.TwoCountsInArgumentsKernel),
            static (r, c) => K.LaunchTwoCountsInArgumentsKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX,
                sharedMemBytes: SharedBytes),
            102),
        ["CountInAnUntakenBranch"] = Case(nameof(K.CountInAnUntakenBranchKernel),
            static (r, c) => K.LaunchCountInAnUntakenBranchKernel(r, 0, gridDimX: c.GridX, blockDimX: c.BlockX,
                sharedMemBytes: SharedBytes),
            4101),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_SharedMemoryCreatedInAnExpression_EvaluatesTheCountInPlace(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static DifferentialCase Case(string kernel, Action<int[], LaunchShape> launch, int expected)
    {
        return new DifferentialCase($"{nameof(SharedCountOrderDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers().Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) => Array.Fill(buffers.Get<int>("result"), expected, 0, shape.Rows),
        };
    }
}
