#nullable enable
using System;
using System.Linq;
using K = Kassyi.Curius.Tests.Shared.Differential.ReadOnlyViewHolderKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Failing launches of a kernel that only reads through a read-only view. The write-back that such a launch skips was
/// what waited for the kernel, so each launch has to report its own failure without it.
/// </summary>
/// <remarks>
/// Every CUDA build checks the divisor, and the failing thread records the error and exits, so no launch faults the GPU.
/// The process has one device error slot, so the class runs alone (<see cref="TestCollections.DeviceExclusive"/>).
/// </remarks>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.SadPath)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class ReadOnlyViewHolderFailureTests
{
    [SkippableFact]
    public void ReadHeldArray_RefStructAloneAndTheKernelFails_EachLaunchReportsIt() =>
        HeldAliasRunner.Run("ok,DivideByZeroException,ok,DivideByZeroException", [], static _ =>
            string.Join(",", new[] { 1, 0, 2, 0 }.Select(static divisor =>
            {
                var h = new ReadOnlyLeaves { Leaves = new ViewedLeaf[] { new() { Tag = 1, Extra = [1] } } };
                var error = Record.Exception(() => K.LaunchReadViewOfRefAloneKernel(ref h, divisor, blockDimX: 1));
                return error is null ? "ok" : error.GetType().Name;
            })));
}
