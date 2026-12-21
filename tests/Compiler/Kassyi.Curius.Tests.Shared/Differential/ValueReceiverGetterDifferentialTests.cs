#nullable enable
using System;
using System.Collections.Generic;
using K = Kassyi.Curius.Tests.Shared.Differential.ValueReceiverGetterDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A getter or an indexer that changes its struct, read on a receiver that C# reads as a value, on the CPU paths and
/// CUDA: it changes a copy and leaves the variable the value came from as it was. The reference of each case is the
/// C# of one thread, written out as the number it returns.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class ValueReceiverGetterDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    // The cases by the name of the test: a kernel and the value of one thread t
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        // The getter reads t + 1 on a copy of the counter, which stays t
        ["ConditionalReceiver"] = Case(nameof(K.ReadConditionalKernel),
            static (r, c) => K.LaunchReadConditionalKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t),
        ["FieldOfConditionalReceiver"] = Case(nameof(K.ReadFieldOfConditionalKernel),
            static (r, c) => K.LaunchReadFieldOfConditionalKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t),
        ["PackedConditionalReceiver"] = Case(nameof(K.ReadPackedConditionalKernel),
            static (r, c) => K.LaunchReadPackedConditionalKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t),
        ["AutoPropertyReceiver"] = Case(nameof(K.ReadAutoPropertyKernel),
            static (r, c) => K.LaunchReadAutoPropertyKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t),
        ["NullableValueReceiver"] = Case(nameof(K.ReadNullableValueKernel),
            static (r, c) => K.LaunchReadNullableValueKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t),
        ["CastReceiver"] = Case(nameof(K.ReadCastKernel),
            static (r, c) => K.LaunchReadCastKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t),
        ["CastReceiverOfAMethod"] = Case(nameof(K.CallMethodOnCastKernel),
            static (r, c) => K.LaunchCallMethodOnCastKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 7) * 100 + t),
        ["IndexerOfConditionalReceiver"] = Case(nameof(K.ReadIndexerOfConditionalKernel),
            static (r, c) => K.LaunchReadIndexerOfConditionalKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 3) * 100 + t),

        // The assignment gives the counter 1000: the getter reads 1001 on a copy of it, the variable stays 1000
        ["AssignmentReceiver"] = Case(nameof(K.ReadAssignmentKernel),
            static (r, c) => K.LaunchReadAssignmentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 1001 * 10000 + 1000),

        // A ref conditional is the variable itself: the getter writes through it
        ["RefConditionalReceiver"] = Case(nameof(K.ReadRefConditionalKernel),
            static (r, c) => K.LaunchReadRefConditionalKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t + 1),

        // A ref assignment is the variable it binds: the getter and the indexer write p
        ["RefAssignmentReceiver"] = Case(nameof(K.ReadRefAssignmentKernel),
            static (r, c) => K.LaunchReadRefAssignmentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t + 1),
        ["IndexerOfRefAssignmentReceiver"] = Case(nameof(K.ReadIndexerOfRefAssignmentKernel),
            static (r, c) => K.LaunchReadIndexerOfRefAssignmentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 3) * 100 + t + 3),

        // The getter writes nothing, so a copy and the variable read the same
        ["ReadonlyGetterOfConditionalReceiver"] = Case(nameof(K.ReadReadonlyGetterOfConditionalKernel),
            static (r, c) => K.LaunchReadReadonlyGetterOfConditionalKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static t => t * 100 + t),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_GetterOnAValueReceiver_ChangesACopy(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static DifferentialCase Case(string kernel, Action<int[], LaunchShape> launch, Func<int, int> thread)
    {
        return new DifferentialCase($"{nameof(ValueReceiverGetterDifferentialKernels)}.{kernel}")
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
