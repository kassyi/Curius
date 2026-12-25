#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.StackPointerAcrossSplitDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A pointer to a <c>stackalloc</c> block or a local stays valid across a barrier however the address is carried,
/// as in C# where the memory lives until the method returns (#3106 (a stackalloc pointer returned by a device function
/// or kept in a struct field crosses a barrier)). Every path (managed, native, CUDA) gives t + 5 for thread t. A block of 1 thread
/// has no neighbour to overwrite the memory, and a block of 40 threads ends in a second warp of 8.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class StackPointerAcrossSplitDifferentialTests
{
    private static readonly Dictionary<string, Action<int[], uint>> s_kernels = new()
    {
        ["LocalAddress"] = static (o, n) => K.LaunchLocalAddressKernel(o, gridDimX: 1, blockDimX: n),
        ["ReturnedPointer"] = static (o, n) => K.LaunchReturnedPointerKernel(o, gridDimX: 1, blockDimX: n),
        ["AlignedPointer"] = static (o, n) => K.LaunchAlignedPointerKernel(o, gridDimX: 1, blockDimX: n),
        ["PointerInStruct"] = static (o, n) => K.LaunchPointerInStructKernel(o, gridDimX: 1, blockDimX: n),
        ["PointerInStackBlock"] = static (o, n) => K.LaunchPointerInStackBlockKernel(o, gridDimX: 1, blockDimX: n),
        ["ArgumentOfSuspendingCall"] =
            static (o, n) => K.LaunchArgumentOfSuspendingCallKernel(o, gridDimX: 1, blockDimX: n),
        ["ReceiverBeforeSuspendingIndex"] =
            static (o, n) => K.LaunchReceiverBeforeSuspendingIndexKernel(o, gridDimX: 1, blockDimX: n),
        ["DeclaredInLoop"] = static (o, n) => K.LaunchDeclaredInLoopKernel(o, gridDimX: 1, blockDimX: n),
        ["WrittenInEveryState"] = static (o, n) => K.LaunchWrittenInEveryStateKernel(o, gridDimX: 1, blockDimX: n),
        ["MixedElementSizes"] = static (o, n) => K.LaunchMixedElementSizesKernel(o, gridDimX: 1, blockDimX: n),
        ["BlockOfCallee"] = static (o, n) => K.LaunchBlockOfCalleeKernel(o, gridDimX: 1, blockDimX: n),
        ["LambdaCapture"] = static (o, n) => K.LaunchLambdaCaptureKernel(o, gridDimX: 1, blockDimX: n),
        ["OutVariable"] = static (o, n) => K.LaunchOutVariableKernel(o, gridDimX: 1, blockDimX: n),
        ["OutVariableOfLoop"] = static (o, n) => K.LaunchOutVariableOfLoopKernel(o, gridDimX: 1, blockDimX: n),
        ["OutVariablesOfOneName"] = static (o, n) => K.LaunchOutVariablesOfOneNameKernel(o, gridDimX: 1, blockDimX: n),
        ["OutVariablesAfterBarrier"] =
            static (o, n) => K.LaunchOutVariablesAfterBarrierKernel(o, gridDimX: 1, blockDimX: n),
        ["OutVariableOfSuspendingCall"] =
            static (o, n) => K.LaunchOutVariableOfSuspendingCallKernel(o, gridDimX: 1, blockDimX: n),
        ["OutSpan"] = static (o, n) => K.LaunchOutSpanKernel(o, gridDimX: 1, blockDimX: n),
        ["NameOfAnotherBlock"] = static (o, n) => K.LaunchNameOfAnotherBlockKernel(o, gridDimX: 1, blockDimX: n),
        ["LargeBlock"] = static (o, n) => K.LaunchLargeBlockKernel(o, gridDimX: 1, blockDimX: n),
        ["TwoMediumBlocks"] = static (o, n) => K.LaunchTwoMediumBlocksKernel(o, gridDimX: 1, blockDimX: n),
        ["RefStructField"] = static (o, n) => K.LaunchRefStructFieldKernel(o, gridDimX: 1, blockDimX: n),
        ["RefStructBufferElement"] =
            static (o, n) => K.LaunchRefStructBufferElementKernel(o, gridDimX: 1, blockDimX: n),
        ["RefStructWhole"] = static (o, n) => K.LaunchRefStructWholeKernel(o, gridDimX: 1, blockDimX: n),
        ["RefStructInLoop"] = static (o, n) => K.LaunchRefStructInLoopKernel(o, gridDimX: 1, blockDimX: n),
        ["RefStructBufferPointer"] =
            static (o, n) => K.LaunchRefStructBufferPointerKernel(o, gridDimX: 1, blockDimX: n),
        ["OutRefStruct"] = static (o, n) => K.LaunchOutRefStructKernel(o, gridDimX: 1, blockDimX: n),
        ["OutRefStructInLoop"] = static (o, n) => K.LaunchOutRefStructInLoopKernel(o, gridDimX: 1, blockDimX: n),
        ["DeconstructedVariables"] =
            static (o, n) => K.LaunchDeconstructedVariablesKernel(o, gridDimX: 1, blockDimX: n),
        ["PatternVariable"] = static (o, n) => K.LaunchPatternVariableKernel(o, gridDimX: 1, blockDimX: n),
        ["UnsafeCallerOfSafeCallee"] =
            static (o, n) => K.LaunchUnsafeCallerOfSafeCalleeKernel(o, gridDimX: 1, blockDimX: n),
        ["LargeBlockOfManyCalls"] =
            static (o, n) => K.LaunchLargeBlockOfManyCallsKernel(o, gridDimX: 1, blockDimX: n),
        ["KeywordRefStruct"] =
            static (o, n) => K.LaunchKeywordRefStructKernel(o, gridDimX: 1, blockDimX: n),
        ["LargeBlockOfPointers"] =
            static (o, n) => K.LaunchLargeBlockOfPointersKernel(o, gridDimX: 1, blockDimX: n),
        ["BlockOfRefStructs"] =
            static (o, n) => K.LaunchBlockOfRefStructsKernel(o, gridDimX: 1, blockDimX: n),
        ["RefStructOfUnknownLayout"] =
            static (o, n) => K.LaunchRefStructOfUnknownLayoutKernel(o, gridDimX: 1, blockDimX: n),
        ["LargeRefStruct"] =
            static (o, n) => K.LaunchLargeRefStructKernel(o, gridDimX: 1, blockDimX: n),
        ["SafeCallerOfUnsafeCallee"] = static (o, n) =>
            StackPointerSafeCallerDifferentialKernels.LaunchSafeCallerOfUnsafeCalleeKernel(o, gridDimX: 1, blockDimX: n)
    };

    public static TheoryData<string> KernelNames() => new(s_kernels.Keys.Order(StringComparer.Ordinal));

    [SkippableTheory]
    [MemberData(nameof(KernelNames))]
    [Scenario(TestScenario.Boundary)]
    public void PointerKeptAcrossBarrier_EveryPath_ReadsTheMemoryOfItsThread(string kernel)
    {
        var paths = DiffPaths.Available;
        Assert.NotEmpty(paths);
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            foreach (var blockDimX in (int[])[1, 4, 40])
            {
                var expected = Enumerable.Range(5, blockDimX).ToArray();
                var result = new int[blockDimX];
                path.Run(() => s_kernels[kernel](result, (uint)blockDimX));
                Assert.True(expected.SequenceEqual(result),
                    $"{kernel} on {path.Name} {blockDimX}: got [{string.Join(",", result)}]");
            }
        }
    }
}
