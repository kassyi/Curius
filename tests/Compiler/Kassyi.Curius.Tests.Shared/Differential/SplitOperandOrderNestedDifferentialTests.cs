#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kassyi.Curius.Core;
using Xunit;
using K = Kassyi.Curius.Tests.Shared.Differential.SplitOperandOrderNestedDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// An operand that C# reads before a call that splits and writes it, in the body of every loop, behind a label, in a
/// section of a switch, in an unsafe, checked or unchecked block and in the lambda of a macro (#2589), on the CPU paths and
/// CUDA. The reference is the C# of each thread with every split replaced by what it returns.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class SplitOperandOrderNestedDifferentialTests
{
    private const int Rows = 32;

    // The cases by the name of the test, each a kernel and the C# of one thread of it
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["While"] = Case(nameof(K.WhileKernel),
            static (a, b, c) => K.LaunchWhileKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["WhileWithMask"] = Case(nameof(K.WhileWithMaskKernel),
            static (a, b, c) => K.LaunchWhileWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["Do"] = Case(nameof(K.DoKernel),
            static (a, b, c) => K.LaunchDoKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["DoWithMask"] = Case(nameof(K.DoWithMaskKernel),
            static (a, b, c) => K.LaunchDoWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["For"] = Case(nameof(K.ForKernel),
            static (a, b, c) => K.LaunchForKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForWithMask"] = Case(nameof(K.ForWithMaskKernel),
            static (a, b, c) => K.LaunchForWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForWithoutBraces"] = Case(nameof(K.ForWithoutBracesKernel),
            static (a, b, c) => K.LaunchForWithoutBracesKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForWithoutBracesWithMask"] = Case(nameof(K.ForWithoutBracesWithMaskKernel),
            static (a, b, c) => K.LaunchForWithoutBracesWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForEach"] = Case(nameof(K.ForEachKernel),
            static (a, b, c) => K.LaunchForEachKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, other, t) => ForEachOther(data, other, t)),
        ["ForEachWithMask"] = Case(nameof(K.ForEachWithMaskKernel),
            static (a, b, c) => K.LaunchForEachWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, other, t) => ForEachOther(data, other, t)),
        ["ForUnroll"] = Case(nameof(K.ForUnrollKernel),
            static (a, b, c) => K.LaunchForUnrollKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForUnrollWithMask"] = Case(nameof(K.ForUnrollWithMaskKernel),
            static (a, b, c) => K.LaunchForUnrollWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForUnrollIndex"] = Case(nameof(K.ForUnrollIndexKernel),
            static (a, b, c) => K.LaunchForUnrollIndexKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Add(data, t, 1); Add(data, t, 2); Add(data, t, 2); }),
        ["ForUnrollIndexWithMask"] = Case(nameof(K.ForUnrollIndexWithMaskKernel),
            static (a, b, c) => K.LaunchForUnrollIndexWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Add(data, t, 1); Add(data, t, 2); Add(data, t, 2); }),
        ["ForUnrollExpression"] = Case(nameof(K.ForUnrollExpressionKernel),
            static (a, b, c) => K.LaunchForUnrollExpressionKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Add(data, t, 0); Add(data, t, 1); }),
        ["ForUnrollExpressionWithMask"] = Case(nameof(K.ForUnrollExpressionWithMaskKernel),
            static (a, b, c) => K.LaunchForUnrollExpressionWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Add(data, t, 0); Add(data, t, 1); }),
        ["ForUnrollContext"] = Case(nameof(K.ForUnrollContextKernel),
            static (a, b, c) => K.LaunchForUnrollContextKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Add(data, t, 0); Add(data, t, 1); }),
        ["ForUnrollContextWithMask"] = Case(nameof(K.ForUnrollContextWithMaskKernel),
            static (a, b, c) => K.LaunchForUnrollContextWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Add(data, t, 0); Add(data, t, 1); }),
        ["ForUnrollNested"] = Case(nameof(K.ForUnrollNestedKernel),
            static (a, b, c) => K.LaunchForUnrollNestedKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Add(data, t, 0); Add(data, t, 1); Add(data, t, 2); Add(data, t, 3); }),
        ["ForUnrollNestedWithMask"] = Case(nameof(K.ForUnrollNestedWithMaskKernel),
            static (a, b, c) => K.LaunchForUnrollNestedWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Add(data, t, 0); Add(data, t, 1); Add(data, t, 2); Add(data, t, 3); }),
        ["ForUnrollInSwitch"] = Case(nameof(K.ForUnrollInSwitchKernel),
            static (a, b, c) => K.LaunchForUnrollInSwitchKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForUnrollInSwitchWithMask"] = Case(nameof(K.ForUnrollInSwitchWithMaskKernel),
            static (a, b, c) => K.LaunchForUnrollInSwitchWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["GridStrideLoop"] = Case(nameof(K.GridStrideLoopKernel),
            static (a, b, c) => K.LaunchGridStrideLoopKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Add(data, t, t)),
        ["GridStrideLoopWithMask"] = Case(nameof(K.GridStrideLoopWithMaskKernel),
            static (a, b, c) => K.LaunchGridStrideLoopWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Add(data, t, t)),
        ["GridStrideLoopExpression"] = Case(nameof(K.GridStrideLoopExpressionKernel),
            static (a, b, c) => K.LaunchGridStrideLoopExpressionKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Add(data, t, t)),
        ["GridStrideLoopExpressionWithMask"] = Case(nameof(K.GridStrideLoopExpressionWithMaskKernel),
            static (a, b, c) =>
                K.LaunchGridStrideLoopExpressionWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Add(data, t, t)),
        ["SyncGridBody"] = Case(nameof(K.SyncGridBodyKernel),
            static (a, b, c) => K.LaunchSyncGridBodyKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyWithMask"] = Case(nameof(K.SyncGridBodyWithMaskKernel),
            static (a, b, c) => K.LaunchSyncGridBodyWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyExpression"] = Case(nameof(K.SyncGridBodyExpressionKernel),
            static (a, b, c) => K.LaunchSyncGridBodyExpressionKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["SyncGridBodyExpressionWithMask"] = Case(nameof(K.SyncGridBodyExpressionWithMaskKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyExpressionWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["SyncGridBodyReturn"] = Case(nameof(K.SyncGridBodyReturnKernel),
            static (a, b, c) => K.LaunchSyncGridBodyReturnKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyReturnWithMask"] = Case(nameof(K.SyncGridBodyReturnWithMaskKernel),
            static (a, b, c) => K.LaunchSyncGridBodyReturnWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyReturnDeclarators"] = Case(nameof(K.SyncGridBodyReturnDeclaratorsKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyReturnDeclaratorsKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyReturnDeclaratorsWithMask"] = Case(nameof(K.SyncGridBodyReturnDeclaratorsWithMaskKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyReturnDeclaratorsWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyReturnOut"] = Case(nameof(K.SyncGridBodyReturnOutKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyReturnOutKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyReturnOutWithMask"] = Case(nameof(K.SyncGridBodyReturnOutWithMaskKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyReturnOutWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyReturnOutExpression"] = Case(nameof(K.SyncGridBodyReturnOutExpressionKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyReturnOutExpressionKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyReturnOutExpressionWithMask"] = Case(nameof(K.SyncGridBodyReturnOutExpressionWithMaskKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyReturnOutExpressionWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SwitchSectionOut"] = Case(nameof(K.SwitchSectionOutKernel),
            static (a, b, c) =>
                K.LaunchSwitchSectionOutKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["SwitchSectionOutWithMask"] = Case(nameof(K.SwitchSectionOutWithMaskKernel),
            static (a, b, c) =>
                K.LaunchSwitchSectionOutWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["ForWithoutBracesOut"] = Case(nameof(K.ForWithoutBracesOutKernel),
            static (a, b, c) =>
                K.LaunchForWithoutBracesOutKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForWithoutBracesOutWithMask"] = Case(nameof(K.ForWithoutBracesOutWithMaskKernel),
            static (a, b, c) =>
                K.LaunchForWithoutBracesOutWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["WhileWithoutBracesOut"] = Case(nameof(K.WhileWithoutBracesOutKernel),
            static (a, b, c) =>
                K.LaunchWhileWithoutBracesOutKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["WhileWithoutBracesOutWithMask"] = Case(nameof(K.WhileWithoutBracesOutWithMaskKernel),
            static (a, b, c) =>
                K.LaunchWhileWithoutBracesOutWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SyncGridBodyOutExpression"] = Case(nameof(K.SyncGridBodyOutExpressionKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyOutExpressionKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["SyncGridBodyOutExpressionWithMask"] = Case(nameof(K.SyncGridBodyOutExpressionWithMaskKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyOutExpressionWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["ForUnrollOutExpression"] = Case(nameof(K.ForUnrollOutExpressionKernel),
            static (a, b, c) =>
                K.LaunchForUnrollOutExpressionKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForUnrollOutExpressionWithMask"] = Case(nameof(K.ForUnrollOutExpressionWithMaskKernel),
            static (a, b, c) =>
                K.LaunchForUnrollOutExpressionWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["IfWithForUnrollBranch"] = Case(nameof(K.IfWithForUnrollBranchKernel),
            static (a, b, c) =>
                K.LaunchIfWithForUnrollBranchKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { data[t] = 999; Repeat(data, t, 2); }),
        ["IfWithForUnrollBranchWithMask"] = Case(nameof(K.IfWithForUnrollBranchWithMaskKernel),
            static (a, b, c) =>
                K.LaunchIfWithForUnrollBranchWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { data[t] = 999; Repeat(data, t, 2); }),
        ["SyncGridBodyReturnIf"] = Case(nameof(K.SyncGridBodyReturnIfKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyReturnIfKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["SyncGridBodyReturnIfWithMask"] = Case(nameof(K.SyncGridBodyReturnIfWithMaskKernel),
            static (a, b, c) =>
                K.LaunchSyncGridBodyReturnIfWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["Labeled"] = Case(nameof(K.LabeledKernel),
            static (a, b, c) => K.LaunchLabeledKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["LabeledWithMask"] = Case(nameof(K.LabeledWithMaskKernel),
            static (a, b, c) => K.LaunchLabeledWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["LabeledInFor"] = Case(nameof(K.LabeledInForKernel),
            static (a, b, c) => K.LaunchLabeledInForKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 4)),
        ["LabeledInForWithMask"] = Case(nameof(K.LabeledInForWithMaskKernel),
            static (a, b, c) => K.LaunchLabeledInForWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 4)),
        ["SwitchSection"] = Case(nameof(K.SwitchSectionKernel),
            static (a, b, c) => K.LaunchSwitchSectionKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SwitchSectionWithMask"] = Case(nameof(K.SwitchSectionWithMaskKernel),
            static (a, b, c) => K.LaunchSwitchSectionWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SwitchInFor"] = Case(nameof(K.SwitchInForKernel),
            static (a, b, c) => K.LaunchSwitchInForKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SwitchInForWithMask"] = Case(nameof(K.SwitchInForWithMaskKernel),
            static (a, b, c) => K.LaunchSwitchInForWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForInSwitch"] = Case(nameof(K.ForInSwitchKernel),
            static (a, b, c) => K.LaunchForInSwitchKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ForInSwitchWithMask"] = Case(nameof(K.ForInSwitchWithMaskKernel),
            static (a, b, c) => K.LaunchForInSwitchWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SwitchInSwitch"] = Case(nameof(K.SwitchInSwitchKernel),
            static (a, b, c) => K.LaunchSwitchInSwitchKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["SwitchInSwitchWithMask"] = Case(nameof(K.SwitchInSwitchWithMaskKernel),
            static (a, b, c) => K.LaunchSwitchInSwitchWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["Unsafe"] = Case(nameof(K.UnsafeKernel),
            static (a, b, c) => K.LaunchUnsafeKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["UnsafeWithMask"] = Case(nameof(K.UnsafeWithMaskKernel),
            static (a, b, c) => K.LaunchUnsafeWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["Checked"] = Case(nameof(K.CheckedKernel),
            static (a, b, c) => K.LaunchCheckedKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["CheckedWithMask"] = Case(nameof(K.CheckedWithMaskKernel),
            static (a, b, c) => K.LaunchCheckedWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["Unchecked"] = Case(nameof(K.UncheckedKernel),
            static (a, b, c) => K.LaunchUncheckedKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["UncheckedWithMask"] = Case(nameof(K.UncheckedWithMaskKernel),
            static (a, b, c) => K.LaunchUncheckedWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 1)),
        ["IfInFor"] = Case(nameof(K.IfInForKernel),
            static (a, b, c) => K.LaunchIfInForKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => ConditionThenBranch(data, t)),
        ["IfInForWithMask"] = Case(nameof(K.IfInForWithMaskKernel),
            static (a, b, c) => K.LaunchIfInForWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => ConditionThenBranch(data, t)),
        ["DeclarationInSwitch"] = Case(nameof(K.DeclarationInSwitchKernel),
            static (a, b, c) => K.LaunchDeclarationInSwitchKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Repeat(data, t, 1); data[t] += 7; }),
        ["DeclarationInSwitchWithMask"] = Case(nameof(K.DeclarationInSwitchWithMaskKernel),
            static (a, b, c) => K.LaunchDeclarationInSwitchWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => { Repeat(data, t, 1); data[t] += 7; }),
        ["ShuffleInFor"] = Case(nameof(K.ShuffleInForKernel),
            static (a, b, c) => K.LaunchShuffleInForKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ShuffleInForWithMask"] = Case(nameof(K.ShuffleInForWithMaskKernel),
            static (a, b, c) => K.LaunchShuffleInForWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => Repeat(data, t, 2)),
        ["ReceiverInFor"] = Case(nameof(K.ReceiverInForKernel),
            static (a, b, c) => K.LaunchReceiverInForKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["ReceiverInForWithMask"] = Case(nameof(K.ReceiverInForWithMaskKernel),
            static (a, b, c) => K.LaunchReceiverInForWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["ReceiverInSwitch"] = Case(nameof(K.ReceiverInSwitchKernel),
            static (a, b, c) => K.LaunchReceiverInSwitchKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["ReceiverInSwitchWithMask"] = Case(nameof(K.ReceiverInSwitchWithMaskKernel),
            static (a, b, c) => K.LaunchReceiverInSwitchWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    // mutant: IrSplitLoweringPass.Writer.Descend leaves the body of that statement alone -> 999 * 3 + 12
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_OperandBeforeASplitInANestedBody_IsReadBeforeTheCall(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    private static DifferentialCase Case(string kernel, Action<int[], int[], LaunchShape> launch,
        Action<int[], int[], int> thread) =>
        new($"{nameof(SplitOperandOrderNestedDifferentialKernels)}.{kernel}")
        {
            Shape = LaunchShape.ForRows(Rows, blockX: Rows),
            Seeds = [0, 1],
            Inputs = static (rng, shape) => new DiffBuffers()
                .In("data", Small(rng, shape.Rows, 1))
                .In("other", Small(rng, shape.Rows, 2)),
            Launch = (buffers, shape) => launch(buffers.Get<int>("data"), buffers.Get<int>("other"), shape),
            Reference = (buffers, shape) =>
            {
                for (var t = 0; t < shape.Rows; t++)
                {
                    thread(buffers.Get<int>("data"), buffers.Get<int>("other"), t);
                }
            },
        };

    // The statement of the kernels, count times
    private static void Repeat(int[] data, int t, int count)
    {
        for (var k = 0; k < count; k++)
        {
            data[t] = unchecked(data[t] * 3 + 12);
        }
    }

    // The statement of the kernels whose first operand adds an index
    private static void Add(int[] data, int t, int index) => data[t] = unchecked((data[t] + index) * 3 + 12);

    private static void ForEachOther(int[] data, int[] other, int t)
    {
        foreach (var item in other)
        {
            Repeat(data, t, 1);
            data[t] = unchecked(data[t] + item);
        }
    }

    // The condition leaves 999 in the element, which the branch reads
    private static void ConditionThenBranch(int[] data, int t)
    {
        for (var k = 0; k < 2; k++)
        {
            data[t] = 999;
            Repeat(data, t, 1);
        }
    }

    // Small values, so that no sum of the short kernels overflows
    private static int[] Small(DiffRandom rng, int length, int salt) =>
        Enumerable.Range(0, length).Select(i => (rng.Seed * 31 + i * 7 + salt) % 1000).ToArray();
}
