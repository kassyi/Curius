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
        ["Operand"] = Case(nameof(K.OperandKernel),
            static (r, c) => K.LaunchOperandKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => t + 6),
        ["ReadonlyGetter"] = Case(nameof(K.ReadonlyGetterKernel),
            static (r, c) => K.LaunchReadonlyGetterKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 1) * 100 + t),
        ["ReadonlyMethod"] = Case(nameof(K.ReadonlyMethodKernel),
            static (r, c) => K.LaunchReadonlyMethodKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => (t + 7) * 100 + t),
        ["OrderFieldTarget"] = Case(nameof(K.OrderFieldTargetKernel),
            static (r, c) => K.LaunchOrderFieldTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t + 1, t)),
        ["OrderWholeTarget"] = Case(nameof(K.OrderWholeTargetKernel),
            static (r, c) => K.LaunchOrderWholeTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t + 3, t)),
        ["OrderIntTarget"] = Case(nameof(K.OrderIntTargetKernel),
            static (r, c) => K.LaunchOrderIntTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t + 1, t)),
        ["OrderCompoundTarget"] = Case(nameof(K.OrderCompoundTargetKernel),
            static (r, c) => K.LaunchOrderCompoundTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t + 41, t)),
        ["OrderCoalesceTarget"] = Case(nameof(K.OrderCoalesceTargetKernel),
            static (r, c) => K.LaunchOrderCoalesceTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t, t)),
        ["OrderDeconstruction"] = Case(nameof(K.OrderDeconstructionKernel),
            static (r, c) => K.LaunchOrderDeconstructionKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(2, t + 1, t)),
        ["OrderSetterTarget"] = Case(nameof(K.OrderSetterTargetKernel),
            static (r, c) => K.LaunchOrderSetterTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t + 1, t)),
        ["OrderSetterCompound"] = Case(nameof(K.OrderSetterCompoundKernel),
            static (r, c) => K.LaunchOrderSetterCompoundKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t + 41, t)),
        ["OrderRefFieldArgument"] = Case(nameof(K.OrderRefFieldArgumentKernel),
            static (r, c) => K.LaunchOrderRefFieldArgumentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 40, t + 40, t)),
        ["OrderRefArgument"] = Case(nameof(K.OrderRefArgumentKernel),
            static (r, c) => K.LaunchOrderRefArgumentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 40, t + 40, t)),
        ["OrderInArgument"] = Case(nameof(K.OrderInArgumentKernel),
            static (r, c) => K.LaunchOrderInArgumentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 120, 40, t)),
        ["OrderReceiver"] = Case(nameof(K.OrderReceiverKernel),
            static (r, c) => K.LaunchOrderReceiverKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 40, t + 40, t)),
        ["OrderExtensionReceiver"] = Case(nameof(K.OrderExtensionReceiverKernel),
            static (r, c) => K.LaunchOrderExtensionReceiverKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 40, t + 40, t)),
        ["OrderIndexerReceiver"] = Case(nameof(K.OrderIndexerReceiverKernel),
            static (r, c) => K.LaunchOrderIndexerReceiverKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 40, t + 40, t)),
        ["OrderIndexerTargetValue"] = Case(nameof(K.OrderIndexerTargetValueKernel),
            static (r, c) => K.LaunchOrderIndexerTargetValueKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t + 5, t)),
        ["OrderIndexerTargetIndex"] = Case(nameof(K.OrderIndexerTargetIndexKernel),
            static (r, c) => K.LaunchOrderIndexerTargetIndexKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, 5 + t * 10, t)),
        ["OrderIndexerTargetField"] = Case(nameof(K.OrderIndexerTargetFieldKernel),
            static (r, c) => K.LaunchOrderIndexerTargetFieldKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, t + 15, t)),
        ["OrderIndexerTargetIndexRead"] = Case(nameof(K.OrderIndexerTargetIndexReadKernel),
            static (r, c) => K.LaunchOrderIndexerTargetIndexReadKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t + 405, 40, t)),
        ["OrderInlineArrayTarget"] = Case(nameof(K.OrderInlineArrayTargetKernel),
            static (r, c) => K.LaunchOrderInlineArrayTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, 7, 0)),
        ["OrderInlineArrayRead"] = Case(nameof(K.OrderInlineArrayReadKernel),
            static (r, c) => K.LaunchOrderInlineArrayReadKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t % 3 + 11, t % 3 + 1, t % 3 + 1)),
        ["OrderSpanTarget"] = Case(nameof(K.OrderSpanTargetKernel),
            static (r, c) => K.LaunchOrderSpanTargetKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(0, 7, 0)),
        ["OrderSpanRead"] = Case(nameof(K.OrderSpanReadKernel),
            static (r, c) => K.LaunchOrderSpanReadKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t % 3 + 11, t % 3 + 1, t % 3 + 1)),
        ["OrderInlineArrayCopy"] = Case(nameof(K.OrderInlineArrayCopyKernel),
            static (r, c) => K.LaunchOrderInlineArrayCopyKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t % 3 + 11, 11, t % 3 + 1)),
        ["OrderInlineArrayAfterBarrier"] = Case(nameof(K.OrderInlineArrayAfterBarrierKernel),
            static (r, c) => K.LaunchOrderInlineArrayAfterBarrierKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t % 3 + 11, 11, t % 3 + 1)),
        ["OrderPointerRead"] = Case(nameof(K.OrderPointerReadKernel),
            static (r, c) => K.LaunchOrderPointerReadKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => Pack(t % 3 + 11, 1, t % 3 + 1)),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_RefAssignmentAsAnExpression_IsTheVariableItBinds(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static int Pack(int read, int q, int p) => read * 1000000 + q * 1000 + p;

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
