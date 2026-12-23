#nullable enable
namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests for the order and the number of getter calls in an assignment target and in an <c>in</c>
/// argument: every path runs each getter once, where C# does (#2335, #2848, #2910).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
public class GetterCallEffectsDifferentialTests
{
    private const int Rows = 128;

    internal static readonly DifferentialCase s_refGetterTarget = DiffCases.Create(
        GetterCallEffectsDifferentialKernels.LaunchRefGetterTargetKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("xs", DiffValues.Int32(rng, rows))
            .Out<int>("cells", rows * 2, OutputPolicy.Exact)
            .Out<int>("r", rows * GetterCallEffectsDifferentialKernels.TargetForms * 3, OutputPolicy.Exact),
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        firstInputName: "xs",
        secondInputName: "cells",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var r = b.Get<int>("r");
            for (int tid = 0; tid < xs.Length; tid++)
            {
                int x = xs[tid] & 0x3FF;
                int[] written = [x + 7, x + 1, x + 7, x + 7, 1];
                for (int form = 0; form < written.Length; form++)
                {
                    int at = ((tid * written.Length) + form) * 3;
                    r[at] = written[form];
                    r[at + 1] = x + 100;
                    r[at + 2] = 1;
                }

                b.Get<int>("cells")[tid * 2] = 1;
                b.Get<int>("cells")[(tid * 2) + 1] = x + 100;
            }
        });

    internal static readonly DifferentialCase s_inGetterArgument = DiffCases.Create(
        GetterCallEffectsDifferentialKernels.LaunchInGetterArgumentKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("xs", DiffValues.Int32(rng, rows))
            .Out<int>("r", rows * GetterCallEffectsDifferentialKernels.ArgumentForms, OutputPolicy.Exact),
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var r = b.Get<int>("r");
            for (int i = 0; i < r.Length; i++)
            {
                // The first value is read before the counter changes, the second one after
                int x = xs[i / GetterCallEffectsDifferentialKernels.ArgumentForms] & 0x3FF;
                r[i] = (x * GetterCallEffectsDifferentialKernels.Scale) + x + 1;
            }
        });

    internal static readonly DifferentialCase s_macroGetterOperand = DiffCases.Create(
        GetterCallEffectsDifferentialKernels.LaunchMacroGetterOperandKernel,
        inputs: static (rng, rows) => new DiffBuffers()
            .In("xs", DiffValues.Int32(rng, rows))
            .Out<int>("r", rows * GetterCallEffectsDifferentialKernels.MacroForms, OutputPolicy.Exact),
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var r = b.Get<int>("r");
            for (int tid = 0; tid < xs.Length; tid++)
            {
                // The macro gives left + right + 100 * left. The operands are (x + 1, x + 1), then (x, x + 1)
                int x = xs[tid] & 0x3FF;
                r[tid * 2] = 102 * (x + 1);
                r[(tid * 2) + 1] = (102 * x) + 1;
            }
        });

    [SkippableFact]
    public void AssignmentTarget_RefReturningGetter_RunsOnceBeforeTheRightSide() =>
        DifferentialRunner.Run(s_refGetterTarget);

    [SkippableFact]
    public void InArgument_GetterThatReturnsAValue_RunsBeforeLaterOperands() =>
        DifferentialRunner.Run(s_inGetterArgument);

    [SkippableFact]
    public void MacroOperand_GetterThatReturnsAValue_RunsBeforeTheRightOperand() =>
        DifferentialRunner.Run(s_macroGetterOperand);
}
