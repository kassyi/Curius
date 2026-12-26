#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using K = Kassyi.Curius.Tests.Shared.Differential.ParameterReplacedAfterBarrierDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A by-value parameter that is changed before a barrier and has a new value on every path to a read after it, or of
/// which only another field is read: the CPU state machine runs these forms (none is CURI0039) with the values of C#.
/// The input holds 10, 11, ... 17, and each reference is the C# of one thread, written out.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class ParameterReplacedAfterBarrierDifferentialTests
{
    private static readonly LaunchShape s_shape = LaunchShape.ForRows(64, blockX: 32);

    private static readonly Dictionary<string, (int Form, Func<int, int> Thread)> s_cases = new()
    {
        ["BothBranches"] = (0, static t => 11 + (t % 2 == 0 ? 13 : 15)),
        ["AllSections"] = (1, static t => 11 + 13 + t % 3 * 2),
        ["BranchOrReturn"] = (2, static t => t % 2 == 0 ? 11 + 13 : 11),
        ["BeforeAGotoLoop"] = (3, static _ => 11 + 13 + 14),
        ["ForInitializer"] = (4, static _ => 11 + 15 + 16),
        ["BothArms"] = (5, static t => t % 2 == 0 ? 11 + 13 + 14 : 11 + 15 + 16),
        ["DoBody"] = (6, static _ => 11 + 13),
        ["CheckedBlock"] = (7, static _ => 11 + 13),
        ["ChangeThatReturns_Taken"] = (8, static _ => 11),
        ["ChangeThatReturns_NotTaken"] = (9, static _ => 10),
        ["RightOfAnd"] = (10, static t => t % 2 == 0 ? 11 + 14 : 11),
        ["EndlessLoop"] = (11, static _ => 11 + 14),
        ["OtherField"] = (12, static _ => 100 + 14),
        ["FieldReplacedAgain"] = (13, static _ => 100 + 9 + 9),
        ["OtherFieldInALaterStatement"] = (14, static _ => 100 + 14),
        ["OtherFieldThanTheArgument"] = (15, static _ => 7 + 100 + 14),
        ["OtherNestedField"] = (16, static _ => 7 + 100 + 2),
        ["OtherAutoProperty"] = (17, static _ => 7 + 100 + 5),
        ["OtherScalarField"] = (18, static _ => 7 + 100 + 5),
        ["OtherFieldThanTheMethodChanges"] = (19, static _ => 5 + 3 + 100 + 3),
        ["OtherFieldThanTheGetterChanges"] = (20, static _ => 6 + 100 + 3),
        ["OtherFieldThanTheGetterReads"] = (21, static _ => 7 + 100 + 10),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_ParameterWithNoLostChangeAfterABarrier_ReadsTheValueOfCSharp(string name)
    {
        var (form, thread) = s_cases[name];
        DifferentialRunner.Run(new DifferentialCase($"{nameof(K)}.{nameof(K.ReplacedKernel)}.{name}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers()
                .In("v", Enumerable.Range(10, 8).ToArray())
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => K.LaunchReplacedKernel(buffers.Get<int>("result"), buffers.Get<int>("v"), form,
                gridDimX: shape.GridX, blockDimX: shape.BlockX),
            Reference = (buffers, shape) =>
            {
                var result = buffers.Get<int>("result");
                for (var t = 0; t < shape.Rows; t++)
                {
                    result[t] = thread(t);
                }
            },
        });
    }
}
