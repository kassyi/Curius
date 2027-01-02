#nullable enable
using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests of a <c>Gpu.SyncThreads()</c> written in a struct accessor or operator: every thread of the block
/// waits in the member, on the CPU paths as on CUDA.
/// </summary>
public class StructMemberBarrierDifferentialTests
{
    private const int Threads = NeighborCells.Threads;

    // expected gives the columns of a row from the index of the neighbor of its thread; the last member of the kernel
    // that writes the scratch cells leaves lastWritten in the cell of a thread
    private static DifferentialCase Case(
        Int32PairLaunch launch,
        string[] columns,
        Func<int, int[]> expected,
        Func<int, int> lastWritten,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (_, rows) => new DiffBuffers()
                .Out<int>("scratch", rows, ["cell"], OutputPolicy.Exact)
                .Out<int>("dst", rows, columns, OutputPolicy.Exact),
            shape: LaunchShape.ForRows(2 * Threads, blockX: Threads),
            inputName: "scratch",
            reference: (b, _) =>
            {
                var scratch = b.Get<int>("scratch");
                var dst = b.Get<int>("dst");
                for (int row = 0; row < scratch.Length; row++)
                {
                    int thread = row % Threads;
                    scratch[row] = lastWritten(thread);
                    expected((thread + 1) % Threads).CopyTo(dst, row * columns.Length);
                }
            },
            launchExpression: launchExpression);

    internal static readonly DifferentialCase s_memberKinds = Case(
        StructMemberBarrierDifferentialKernels.LaunchMemberKindsKernel,
        ["getter", "setter", "indexer", "conversion", "operator_true", "nested_getter"],
        static next =>
        [
            next * 3 + 1, next * 2 + 9, next + 7, next + 50, (next & 1) != 0 ? 1 : 2, next * 3 + 1001
        ],
        static thread => thread * 3 + 1);

    internal static readonly DifferentialCase s_onlyMember = Case(
        StructMemberBarrierDifferentialKernels.LaunchOnlyMemberKernel,
        ["getter"],
        static next => [next * 3 + 1],
        static thread => thread * 3 + 1);

    internal static readonly DifferentialCase s_onlyForwarded = Case(
        StructMemberBarrierDifferentialKernels.LaunchOnlyForwardedKernel,
        ["forwarded"],
        static next => [next * 3 + 2001],
        static thread => thread * 3 + 1);

    internal static readonly DifferentialCase s_forwardingKinds = Case(
        StructMemberBarrierDifferentialKernels.LaunchForwardingKindsKernel,
        ["getter", "setter", "conversion", "constructor"],
        static next => [next * 3 + 2001, next * 3 + 21, next * 3 + 3001, next * 3 + 4001],
        static thread => thread * 3 + 1);

    internal static readonly DifferentialCase s_onlyImported = Case(
        StructMemberBarrierDifferentialKernels.LaunchOnlyImportedKernel,
        ["neighbor"],
        static next => [next + 3],
        static thread => thread + 3);

    internal static readonly DifferentialCase s_onlyImportedForwarded = Case(
        StructMemberBarrierDifferentialKernels.LaunchOnlyImportedForwardedKernel,
        ["forwarded"],
        static next => [next + 1003],
        static thread => thread + 3);

    internal static readonly DifferentialCase s_places = Case(
        StructMemberBarrierDifferentialKernels.LaunchPlacesKernel,
        ["loop", "device_function", "compound_assignment", "conditional_access", "local_function", "condition"],
        static next =>
        [
            (next * 3 + 1) * 6, next * 3 + 6, 4 + next, next * 3 + 1, next * 3 + 2, (next & 1) != 0 ? 1 : 2
        ],
        static thread => thread);

    internal static readonly DifferentialCase s_onlyImportedInMember = Case(
        StructMemberBarrierDifferentialKernels.LaunchOnlyImportedInMemberKernel,
        ["neighbor"],
        static next => [next + 2003],
        static thread => thread + 3);

    internal static readonly DifferentialCase s_onlyImportedInFunction = Case(
        StructMemberBarrierDifferentialKernels.LaunchOnlyImportedInFunctionKernel,
        ["neighbor"],
        static next => [next + 3003],
        static thread => thread + 3);

    internal static readonly DifferentialCase s_sharedStruct = Case(
        StructMemberBarrierDifferentialKernels.LaunchSharedStructKernel,
        ["neighbor"],
        static next => [next + 3],
        static thread => thread + 3);

    internal static readonly DifferentialCase s_firstModel = Case(
        StructMemberBarrierDifferentialKernels.LaunchFirstModelKernel,
        ["neighbor"],
        static next => [next + 3],
        static thread => thread + 3);

    internal static readonly DifferentialCase s_secondModel = Case(
        StructMemberBarrierDifferentialKernels.LaunchSecondModelKernel,
        ["neighbor"],
        static next => [next + 3],
        static thread => thread + 3);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void StructMemberBarrier_InEachKindOfMember_WaitsForTheBlock() =>
        DifferentialRunner.Run(s_memberKinds);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void StructMemberBarrier_AsTheOnlyBarrierOfAKernel_WaitsForTheBlock() =>
        DifferentialRunner.Run(s_onlyMember);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void StructMemberBarrier_ThroughAMemberWithoutTheAttribute_WaitsForTheBlock()
    {
        DifferentialRunner.Run(s_onlyForwarded);
        DifferentialRunner.Run(s_forwardingKinds);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void StructMemberBarrier_InAStructOfAnotherAssembly_WaitsForTheBlock()
    {
        DifferentialRunner.Run(s_onlyImported);
        DifferentialRunner.Run(s_onlyImportedForwarded);
        DifferentialRunner.Run(s_onlyImportedInMember);
        DifferentialRunner.Run(s_onlyImportedInFunction);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void StructMemberBarrier_CalledInEachPlace_WaitsForTheBlock() =>
        DifferentialRunner.Run(s_places);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void StructMemberBarrier_StructSharedWithAStateMachineKernel_LeavesThatKernelCorrect() =>
        DifferentialRunner.Run(s_sharedStruct);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void StructMemberBarrier_StructDefinedByAStateMachineKernel_WaitsInTheStackKernel()
    {
        DifferentialRunner.Run(s_firstModel);
        DifferentialRunner.Run(s_secondModel);
    }
}
