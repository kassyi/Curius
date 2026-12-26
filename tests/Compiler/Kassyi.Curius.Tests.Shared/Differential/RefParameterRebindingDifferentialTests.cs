#nullable enable
using System;
using System.Collections.Generic;
using K = Kassyi.Curius.Tests.Shared.Differential.RefParameterRebindingDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A ref assignment to a <c>ref</c>, <c>in</c>, <c>out</c> or <c>ref readonly</c> parameter binds the parameter to
/// another variable, on the CPU paths and CUDA. The reference of each case is the C# of one thread, written out.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class RefParameterRebindingDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["Bool"] = Case(nameof(K.BoolKernel),
            static (r, c) => K.LaunchBoolKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t % 2 == 0 ? 1 : 0, 0, t % 2 == 0 ? 1 : 0)),
        ["Write"] = Case(nameof(K.WriteKernel),
            static (r, c) => K.LaunchWriteKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 7, 5, t + 7)),
        ["Parentheses"] = Case(nameof(K.ParenthesesKernel),
            static (r, c) => K.LaunchParenthesesKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 3, 1, t + 3)),
        ["Struct"] = Case(nameof(K.StructKernel),
            static (r, c) => K.LaunchStructKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t, 1, 9)),
        ["In"] = Case(nameof(K.InKernel),
            static (r, c) => K.LaunchInKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(200 + t, 2, t)),
        ["RefReadOnly"] = Case(nameof(K.RefReadOnlyKernel),
            static (r, c) => K.LaunchRefReadOnlyKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(6, 2, 6)),
        ["Out"] = Case(nameof(K.OutKernel),
            static (r, c) => K.LaunchOutKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(8, 4, 8)),
        ["Loop"] = Case(nameof(K.LoopKernel),
            static (r, c) => K.LaunchLoopKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => LoopReference(t % 4)),
        ["Operand"] = Case(nameof(K.OperandKernel),
            static (r, c) => K.LaunchOperandKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 1, 1, t)),
        ["Target"] = Case(nameof(K.TargetKernel),
            static (r, c) => K.LaunchTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, 1, 3)),
        ["ValueOrder"] = Case(nameof(K.ValueOrderKernel),
            static (r, c) => K.LaunchValueOrderKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t + 1, t)),
        ["TargetOrder"] = Case(nameof(K.TargetOrderKernel),
            static (r, c) => K.LaunchTargetOrderKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, 5, 2)),
        ["PassOn"] = Case(nameof(K.PassOnKernel),
            static (r, c) => K.LaunchPassOnKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 1, 1, t + 1)),
        ["Element"] = Case(nameof(K.ElementKernel),
            static (r, c) => K.LaunchElementKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 1, 1, t + 1)),
        ["ElementOrder"] = Case(nameof(K.ElementOrderKernel),
            static (r, c) => K.LaunchElementOrderKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(5 + (t + 1) * 10 + t + 1, 1, 0)),
        ["Order"] = Case(nameof(K.OrderKernel),
            static (r, c) => K.LaunchOrderKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 10 + t + 1, 1, t + 1)),
        ["LocalFunction"] = Case(nameof(K.LocalFunctionKernel),
            static (r, c) => K.LaunchLocalFunctionKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 2, 1, t + 2)),
        ["KernelIn"] = Case(nameof(K.KernelInKernel),
            static (r, c) => K.LaunchKernelInKernel(3, 4, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(3, t % 2 == 0 ? 4 : 3, 4)),
        ["KernelRefReadOnly"] = Case(nameof(K.KernelRefReadOnlyKernel),
            static (r, c) => LaunchRefReadOnly(r, c),
            static t => Pack(3, 6, 5)),
        ["KernelElement"] = Case(nameof(K.KernelElementKernel),
            static (r, c) => K.LaunchKernelElementKernel(7, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, 7, t + 6)),
        ["KernelArray"] = Case(nameof(K.KernelArrayKernel),
            static (r, c) => K.LaunchKernelArrayKernel([3], [4], r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, 3, 4)),
        ["KernelRefArray"] = Case(nameof(K.KernelRefArrayKernel),
            static (r, c) => LaunchRefArray(r, c),
            static t => Pack(0, 3, 4)),
        ["KernelBarrier"] = Case(nameof(K.KernelBarrierKernel),
            static (r, c) => K.LaunchKernelBarrierKernel(3, 4, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(6, 4, 0)),
        ["Barrier"] = Case(nameof(K.BarrierKernel),
            static (r, c) => K.LaunchBarrierKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 5, 1, t + 5)),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_RefAssignmentToAParameter_BindsTheOtherVariable(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static void LaunchRefReadOnly(int[] result, LaunchShape shape)
    {
        var x = new RefParameterPair { X = 3, Y = 4 };
        var y = new RefParameterPair { X = 5, Y = 6 };
        K.LaunchKernelRefReadOnlyKernel(in x, in y, result, gridDimX: shape.GridX, blockDimX: shape.BlockX);
    }

    private static void LaunchRefArray(int[] result, LaunchShape shape)
    {
        int[] x = [3];
        int[] y = [4];
        K.LaunchKernelRefArrayKernel(ref x, ref y, result, gridDimX: shape.GridX, blockDimX: shape.BlockX);
    }

    private static int Pack(int returned, int a, int b) => returned * 1000000 + a * 1000 + b;

    // Turn i adds i + 1 to a (even i) or b (odd i); after the last turn the parameter names the other one
    private static int LoopReference(int turns) => turns switch
    {
        0 => Pack(10, 10, 20),
        1 => Pack(20, 11, 20),
        2 => Pack(11, 11, 22),
        _ => Pack(22, 14, 22)
    };

    private static DifferentialCase Case(string kernel, Action<int[], LaunchShape> launch, Func<int, int> thread)
    {
        return new DifferentialCase($"{nameof(RefParameterRebindingDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers().Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) =>
            {
                var result = buffers.Get<int>("result");
                for (var t = 0; t < shape.Rows; t++)
                {
                    result[t] = thread(t);
                }
            },
        };
    }
}
