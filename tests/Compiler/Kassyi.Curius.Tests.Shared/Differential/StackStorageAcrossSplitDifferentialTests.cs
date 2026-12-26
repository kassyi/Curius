#nullable enable
using System;
using System.Linq;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.StackStorageAcrossSplitDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// The elements of an array local that lives across a split point (a block barrier, a warp shuffle, a call that
/// suspends) stay valid until the last state that reads them: each thread reads its own elements, as in C# where the
/// array is a heap object of the thread. Every path (managed, native, CUDA) gives the value of the C# of one thread
/// with each split replaced by what it returns. A block of 1 thread has no neighbour to overwrite the storage, a block
/// of 4 threads has the storage of one array written four times, and a block of 40 threads ends in a second warp of 8.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class StackStorageAcrossSplitDifferentialTests
{
    private static void RunEveryPath(Action<int[], uint> launch, Func<int, int> expectedOfThread, int blockDimX)
    {
        var expected = Enumerable.Range(0, blockDimX).Select(expectedOfThread).ToArray();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var result = new int[blockDimX];
            path.Run(() => launch(result, (uint)blockDimX));
            Assert.True(expected.SequenceEqual(result),
                $"{path.Name} {blockDimX}: expected [{string.Join(",", expected)}], got [{string.Join(",", result)}]");
        }
    }

    // The value of a device function that keeps an array of two elements across a barrier
    private static int Kept(int v) => v * 10 + (v + 1);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionLocal_ReadAfterBarrier_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchCollectionExpressionKernel(o, gridDimX: 1, blockDimX: n),
            static t => -t * 10 + 7, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.Boundary)]
    public void ArrayCreation_SizeOfUnsignedOrLongConstant_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchUnsignedAndLongSizeKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 11 + 34000, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.Boundary)]
    public void StructMember_StackArraysOfItsOwn_AreNotTakenFromTheFrameOfTheKernel(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchStructMemberStorageKernel(o, gridDimX: 1, blockDimX: n),
            static t => (t * 10 + 11) * 1000 + t * 3, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionLocal_WrittenAroundBarriers_KeepsTheWrites(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchWrittenAroundBarriersKernel(o, gridDimX: 1, blockDimX: n),
            static t => (t + 5) * 100 + t + 1, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.Boundary)]
    public void CollectionExpressionLocal_CreatedInLoop_KeepsTheArrayOfEachIteration(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchInLoopKernel(o, gridDimX: 1, blockDimX: n),
            static t =>
            {
                var o = 0;
                for (var i = 0; i < 3; i++)
                {
                    o = o * 10 + (1 + i) + t;
                }

                return o;
            }, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionLocal_AssignedAfterDeclaration_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchAssignedLocalKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 10 + 7, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionField_AssignedToStructField_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchStructFieldKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 10 + 7, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionBranches_ChosenPerThread_KeepTheElementsOfTheChosenBranch(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchConditionalBranchesKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 10 + ((t & 1) == 0 ? 7 : 9), blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void TemporaryArray_PassedToSuspendingCall_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchTemporaryArgumentSuspendingCallKernel(o, gridDimX: 1, blockDimX: n),
            static t => t + 8, blockDimX);

    [SkippableTheory]
    [InlineData(4)]
    [InlineData(32)]
    [InlineData(40)]
    [InlineData(64)]
    [Scenario(TestScenario.Boundary)]
    public void CollectionExpressionLocal_ReadAfterWarpShuffle_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchAcrossShuffleKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 100 + (t ^ 1), blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void SuspendingCallee_KeepsAnArrayInItsFrame_ForEachCall(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchSuspendingCalleeKernel(o, gridDimX: 1, blockDimX: n),
            static t => Kept(t) * 100 + Kept(t + 1), blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.Boundary)]
    public void SuspendingCallee_CalledInLoop_KeepsAnArrayInItsFrameForEachIteration(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchSuspendingCalleeLoopKernel(o, gridDimX: 1, blockDimX: n),
            static t => Kept(t) + Kept(t + 1) + Kept(t + 2), blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionLocal_PassedAfterBarrier_ReadsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchPassedAfterBarrierKernel(o, gridDimX: 1, blockDimX: n),
            static t => (t + 8) * 10 + 3, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionLocal_PassedToSuspendingCall_ReadsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchPassedToSuspendingCallKernel(o, gridDimX: 1, blockDimX: n),
            static t => (t + 8) + t, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void TemporaryArray_BeforeSuspendingArgument_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchTemporaryBeforeSuspendingArgumentKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 100 + (t + 2) + 1, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionLocal_WrittenThroughAlias_IsSeenByTheLocal(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchAliasKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 10 + 9, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionLocal_OfStructs_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchStructElementsKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 100 + t, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.Boundary)]
    public void CollectionExpressionLocal_DeclaredAfterFirstBarrier_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchDeclaredAfterBarrierKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 10 + 7, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionLocals_TwoAcrossOneBarrier_KeepSeparateStorage(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchTwoArraysKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 1000 + 100 + t * 2 * 10 + 3, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpressionLocal_ForEachSourceWithBarrier_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchForEachSourceKernel(o, gridDimX: 1, blockDimX: n),
            static t => t + 1 + 2, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpression_InLambdaBody_IsStillItsOwnArray(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchLambdaArrayKernel(o, gridDimX: 1, blockDimX: n),
            static t => t + 1, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionExpression_InLocalFunction_IsStillItsOwnArray(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchLocalFunctionArrayKernel(o, gridDimX: 1, blockDimX: n),
            static t => (t + 2) * 10 + (t + 1 + 2), blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayCreationWithElements_ReadAfterBarrier_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchArrayCreationInitializerKernel(o, gridDimX: 1, blockDimX: n),
            static t => -t * 10 + 7, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedArrayCreation_ReadAfterBarrier_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchImplicitArrayCreationKernel(o, gridDimX: 1, blockDimX: n),
            static t => -t * 10 + 7, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayInitializerWithoutType_ReadAfterBarrier_KeepsTheElementsOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchBareArrayInitializerKernel(o, gridDimX: 1, blockDimX: n),
            static t => -t * 10 + 7, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayWithLength_WrittenBeforeBarrier_KeepsTheWriteOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchArrayWithLengthKernel(o, gridDimX: 1, blockDimX: n),
            static t => -t * 10, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedArrayWithLength_WrittenBeforeBarrier_KeepsTheWriteOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchImplicitlyTypedArrayWithLengthKernel(o, gridDimX: 1, blockDimX: n),
            static t => -t * 10, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.Boundary)]
    public void ArrayWithLength_CreatedInLoop_IsZeroedOnEveryIteration(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchArrayWithLengthInLoopKernel(o, gridDimX: 1, blockDimX: n),
            static t => 3 * (t + 1), blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void TupleArrayWithLength_WrittenBeforeBarrier_KeepsTheWritesOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchTupleArrayWithLengthKernel(o, gridDimX: 1, blockDimX: n),
            static t => t * 100 + (t + 1), blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void ConditionalAccess_ArrayKeptAcrossBarrier_ReadsAndWritesTheArrayOfEachThread(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchConditionalAccessKernel(o, gridDimX: 1, blockDimX: n),
            static t => 3 * 100000 + (2 * t + 1) * 1000 + t, blockDimX);

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(40)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalFunctionTemporary_CalledOnBothSidesOfBarrier_SumsItsOwnArray(int blockDimX) =>
        RunEveryPath(
            static (o, n) => K.LaunchLocalFunctionTemporaryKernel(o, gridDimX: 1, blockDimX: n),
            static t => (t + 5) * 10 + (t + 6), blockDimX);
}
