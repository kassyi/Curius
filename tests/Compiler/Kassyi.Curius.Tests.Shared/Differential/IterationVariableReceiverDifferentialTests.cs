#nullable enable
using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests for a mutating struct method or getter called on a <see langword="foreach"/>, <see langword="using"/>
/// or pattern variable: C# passes the variable itself (no defensive copy), and managed, native and CUDA agree. Only
/// <see langword="in"/>, <see langword="ref readonly"/> and <see langword="readonly"/> variables, and the fields of a
/// <see langword="foreach"/> or <see langword="using"/> variable, are copied.
/// </summary>
public class IterationVariableReceiverDifferentialTests
{
    private const int ThreadCount = 4;

    private static int[] SequentialData()
    {
        var data = new int[ThreadCount];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = i + 1;
        }

        return data;
    }

    // 1..12: three consecutive elements per thread
    private static IterVarCounter[] SequentialCounters()
    {
        var items = new IterVarCounter[ThreadCount * 3];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = new IterVarCounter(i + 1);
        }

        return items;
    }

    private static DifferentialCase CreateCounterCase(
        DiffLaunch<int[], IterVarCounter[], int[]> launch,
        Action<IterVarCounter[], int[]> assertThreadZero,
        Action<DiffBuffers, LaunchShape>? reference = null,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        new(DiffKernelNames.FromLaunchExpression(launchExpression, paramName: nameof(launch)))
        {
            Shape = LaunchShape.ForRows(ThreadCount, blockX: ThreadCount),
            Seeds = [0],
            Inputs = (_, _) => new DiffBuffers()
                .In("data", SequentialData(), OutputPolicy.Exact)
                .In("items", SequentialCounters())
                .Out<int>("r", ThreadCount * 2, OutputPolicy.Exact),
            OracleIsLaunch = reference is null,
            Reference = reference,
            Launch = (b, s) => launch(
                b.Get<int>("data"),
                b.Get<IterVarCounter>("items"),
                b.Get<int>("r"),
                s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            Verify = (actual, _) =>
            {
                assertThreadZero(actual.Get<IterVarCounter>("items"), actual.Get<int>("r"));
                return PropertyResult.Passed;
            },
        };

    // Items 1..12 each get +5 through the variable: sum of (x + 5) = 78 + 60 = 138, in the return values and in X.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableMethodCall_MutatingMethod_ChangesVariableNotArray_MatchesOracle() =>
        DifferentialRunner.Run(CreateCounterCase(
            IterationVariableReceiverKernels.LaunchForeachMethodKernel,
            static (items, r) =>
            {
                Assert.Equal(138, r[0]);
                Assert.Equal(138, r[1]);
                Assert.Equal(1, items[0].X);
            }));

    // Next is AddGet(1): sum of (x + 1) = 78 + 12 = 90.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableGetter_MutatingGetter_ChangesVariable_MatchesOracle() =>
        DifferentialRunner.Run(CreateCounterCase(
            IterationVariableReceiverKernels.LaunchForeachGetterKernel,
            static (items, r) =>
            {
                Assert.Equal(90, r[0]);
                Assert.Equal(90, r[1]);
                Assert.Equal(1, items[0].X);
            }));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingVariableMethodCall_MutatingMethod_ChangesVariable_MatchesOracle() =>
        DifferentialRunner.Run(CreateCounterCase(
            IterationVariableReceiverKernels.LaunchUsingVariableKernel,
            static (_, r) =>
            {
                Assert.Equal(8, r[0]);
                Assert.Equal(8, r[1]);
            }));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingStatementMethodCall_MutatingMethod_ChangesVariable_MatchesOracle() =>
        DifferentialRunner.Run(CreateCounterCase(
            IterationVariableReceiverKernels.LaunchUsingStatementKernel,
            static (_, r) =>
            {
                Assert.Equal(8, r[0]);
                Assert.Equal(8, r[1]);
            }));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void PatternVariableMethodCall_MutatingMethod_ChangesVariable_MatchesOracle() =>
        DifferentialRunner.Run(CreateCounterCase(
            IterationVariableReceiverKernels.LaunchPatternVariableKernel,
            static (_, r) =>
            {
                Assert.Equal(8, r[0]);
                Assert.Equal(8, r[1]);
            }));

    // The barrier makes the CPU paths lower the foreach to an indexed loop with an ordinary local. C# cannot run the
    // kernel as the oracle (it reaches Gpu.SyncThreads), so the reference is the foreach written for one thread.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ForeachVariableAcrossBarrier_MutatingMethod_ChangesVariable_MatchesOracle() =>
        DifferentialRunner.Run(CreateCounterCase(
            IterationVariableReceiverKernels.LaunchForeachAcrossBarrierKernel,
            static (items, r) =>
            {
                Assert.Equal(138, r[0]);
                Assert.Equal(138, r[1]);
                Assert.Equal(1, items[0].X);
            },
            static (b, _) =>
            {
                var items = b.Get<IterVarCounter>("items");
                var r = b.Get<int>("r");
                for (var t = 0; t < ThreadCount; t++)
                {
                    var sum = 0;
                    var ret = 0;
                    foreach (var c in items)
                    {
                        ret += c.AddGet(5);
                        sum += c.X;
                    }

                    r[t * 2] = sum;
                    r[t * 2 + 1] = ret;
                }
            }));

    // Thread 0 sees items 1, 2, 3: the copy of each element is changed (6 + 7 + 8 = 21), the span keeps 1.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ForeachSpanVariable_MutatingMethod_LeavesSpanUnchanged_MatchesOracle() =>
        DifferentialRunner.Run(CreateCounterCase(
            IterationVariableReceiverKernels.LaunchForeachSpanVariableKernel,
            static (items, r) =>
            {
                Assert.Equal(21, r[0]);
                Assert.Equal(1, r[1]);
                Assert.Equal(1, items[0].X);
            }));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ForeachRefVariable_MutatingMethod_WritesThroughToSpan_MatchesOracle() =>
        DifferentialRunner.Run(CreateCounterCase(
            IterationVariableReceiverKernels.LaunchForeachRefVariableKernel,
            static (items, r) =>
            {
                Assert.Equal(21, r[0]);
                Assert.Equal(6, r[1]);
                Assert.Equal(6, items[0].X);
            }));

    // The opposite side: a ref readonly variable is readonly, so C# calls the method on a copy (sum 1 + 2 + 3).
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.SadPath)]
    public void ForeachRefReadonlyVariable_MutatingMethod_CopiesAndLeavesSpan_MatchesOracle() =>
        DifferentialRunner.Run(CreateCounterCase(
            IterationVariableReceiverKernels.LaunchForeachRefReadonlyVariableKernel,
            static (items, r) =>
            {
                Assert.Equal(6, r[0]);
                Assert.Equal(21, r[1]);
                Assert.Equal(1, items[0].X);
            }));

    private static DifferentialCase CreateFieldCase(
        DiffLaunch<int[], IterVarOuter[], int[]> launch,
        int sum,
        int ret,
        int firstItem,
        Action<DiffBuffers, LaunchShape>? reference = null,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        new(DiffKernelNames.FromLaunchExpression(launchExpression, paramName: nameof(launch)))
        {
            Shape = LaunchShape.ForRows(ThreadCount, blockX: ThreadCount),
            Seeds = [0],
            Inputs = (_, _) => new DiffBuffers()
                .In("data", SequentialData(), OutputPolicy.Exact)
                .In("items", Array.ConvertAll(SequentialCounters(), static c => new IterVarOuter { Inner = c }))
                .Out<int>("r", ThreadCount * 2, OutputPolicy.Exact),
            OracleIsLaunch = reference is null,
            Reference = reference,
            Launch = (b, s) => launch(
                b.Get<int>("data"),
                b.Get<IterVarOuter>("items"),
                b.Get<int>("r"),
                s.GridX, s.GridY, s.GridZ, s.BlockX, s.BlockY, s.BlockZ, 0, default, default),
            Verify = (actual, _) =>
            {
                Assert.Equal(sum, actual.Get<int>("r")[0]);
                Assert.Equal(ret, actual.Get<int>("r")[1]);
                Assert.Equal(firstItem, actual.Get<IterVarOuter>("items")[0].Inner.X);
                return PropertyResult.Passed;
            },
        };

    private static Action<DiffBuffers, LaunchShape> SameInEveryThread(int sum, int ret) => (b, _) =>
    {
        var r = b.Get<int>("r");
        for (var t = 0; t < ThreadCount; t++)
        {
            r[t * 2] = sum;
            r[t * 2 + 1] = ret;
        }
    };

    // Items 1..12: each call returns x + 5 (138), and the field of the variable keeps x (78).
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableField_MutatingMethod_ChangesCopy_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchForeachFieldMethodKernel,
            sum: 78,
            ret: 138,
            firstItem: 1));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableField_MutatingGetter_ChangesCopy_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchForeachFieldGetterKernel,
            sum: 78,
            ret: 90,
            firstItem: 1));

    // C# cannot run a kernel with a barrier as the oracle: the reference is the result of the kernel above.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ForeachVariableFieldAcrossBarrier_MutatingMethod_ChangesCopy_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchForeachFieldAcrossBarrierKernel,
            sum: 78,
            ret: 138,
            firstItem: 1,
            reference: SameInEveryThread(78, 138)));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingVariableField_MutatingMethod_ChangesCopy_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchUsingFieldMethodKernel,
            sum: 3,
            ret: 8,
            firstItem: 1));

    // checked(x) and unchecked(x) around a readonly field, its receiver or its root: C# still calls on a copy
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void InParameterWrappedFieldAcrossBarrier_MutatingMembers_ChangeCopies_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchInParameterWrappedFieldAcrossBarrierKernel,
            sum: 3,
            ret: 848,
            firstItem: 1,
            reference: SameInEveryThread(3, 848)));

    // Items 1..12: each item returns (x + 5) + (x + 1) + (x + 5) = 3x + 11, in all 3 * 78 + 11 * 12 = 366
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ForeachWrappedFieldAcrossBarrier_MutatingMembers_ChangeCopies_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchForeachWrappedFieldAcrossBarrierKernel,
            sum: 78,
            ret: 366,
            firstItem: 1,
            reference: SameInEveryThread(78, 366)));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void InParameterFieldAcrossBarrier_MutatingMethod_ChangesCopy_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchInParameterFieldAcrossBarrierKernel,
            sum: 3,
            ret: 8,
            firstItem: 1,
            reference: SameInEveryThread(3, 8)));

    // Two writes of 7 to the first element; a getter called on the variable itself gives 7 and 7 + 2.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void InParameterFieldAcrossBarrier_AssignedRefGetter_ChangesCopy_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchInParameterRefGetterAcrossBarrierKernel,
            sum: 14,
            ret: 0,
            firstItem: 1,
            reference: SameInEveryThread(14, 0)));

    // Next adds 1 and the indexer 5, each on a copy: sum of (x + 1) + (x + 5) = 228.
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ForeachVariableFieldAcrossBarrier_MutatingAccessors_ChangeCopies_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchForeachFieldAccessorsAcrossBarrierKernel,
            sum: 78,
            ret: 228,
            firstItem: 1,
            reference: SameInEveryThread(78, 228)));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ForeachRefVariableField_MutatingMethod_WritesThroughToSpan_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchForeachRefFieldMethodKernel,
            sum: 21,
            ret: 21,
            firstItem: 6));

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void PatternVariableField_MutatingMethod_ChangesVariable_MatchesOracle() =>
        DifferentialRunner.Run(CreateFieldCase(
            IterationVariableReceiverKernels.LaunchPatternFieldMethodKernel,
            sum: 8,
            ret: 8,
            firstItem: 1));
}
