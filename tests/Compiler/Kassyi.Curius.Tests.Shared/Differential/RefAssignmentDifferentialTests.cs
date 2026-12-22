#nullable enable
using System;
using System.Collections.Generic;
using K = Kassyi.Curius.Tests.Shared.Differential.RefAssignmentDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A ref assignment used as an expression is the variable it binds, on the CPU paths and CUDA. The reference of each
/// case is the C# of one thread, written out as the number it returns.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class RefAssignmentDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    // The cases by the name of the test: a kernel and the value of one thread t
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["Getter"] = Case(nameof(K.GetterKernel),
            static (r, c) => K.LaunchGetterKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t + 1),
        ["Indexer"] = Case(nameof(K.IndexerKernel),
            static (r, c) => K.LaunchIndexerKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 3) * 100 + t + 3),
        ["Method"] = Case(nameof(K.MethodKernel),
            static (r, c) => K.LaunchMethodKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 7) * 100 + t + 7),
        ["RefExtension"] = Case(nameof(K.RefExtensionKernel),
            static (r, c) => K.LaunchRefExtensionKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 5) * 100 + t + 5),
        ["RefArgument"] = Case(nameof(K.RefArgumentKernel),
            static (r, c) => K.LaunchRefArgumentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 5) * 100 + t + 5),
        ["InArgument"] = Case(nameof(K.InArgumentKernel),
            static (r, c) => K.LaunchInArgumentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => t * 100 + t),
        ["RefLocal"] = Case(nameof(K.RefLocalKernel),
            static (r, c) => K.LaunchRefLocalKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t + 1),
        ["Target"] = Case(nameof(K.TargetKernel),
            static (r, c) => K.LaunchTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 2) * 100 + t + 2),
        ["Field"] = Case(nameof(K.FieldKernel),
            static (r, c) => K.LaunchFieldKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 4) * 100 + t + 4),
        ["Value"] = Case(nameof(K.ValueKernel),
            static (r, c) => K.LaunchValueKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t),
        ["ReadonlyGetter"] = Case(nameof(K.ReadonlyGetterKernel),
            static (r, c) => K.LaunchReadonlyGetterKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t),
        ["ReadonlyMethod"] = Case(nameof(K.ReadonlyMethodKernel),
            static (r, c) => K.LaunchReadonlyMethodKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 7) * 100 + t),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_RefAssignmentAsAnExpression_IsTheVariableItBinds(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static DifferentialCase Case(string kernel, Action<int[], LaunchShape> launch, Func<int, int> thread)
    {
        return new DifferentialCase($"{nameof(RefAssignmentDifferentialKernels)}.{kernel}")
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
