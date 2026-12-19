#nullable enable
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Cuda.Differential;

// The reads in a branch of a function that a loop calls (WarpActiveMaskNestedCallableCudaKernels.CalleeBranch): the
// lanes of different iterations call together in no iteration, but nvcc may join them in the branch
public partial class WarpActiveMaskNestedCallableCudaTests
{
    // Slots 0..3 per iteration, exact; slot 4 the branch read, which may hold a subset of the lanes that break together
    private static void RunStep(System.Action<uint[]> launch) =>
        RunAgainstRule(160, launch, BreakBlockMasks(), BreakBlockRuleFrom, BreakBlockRuleTo);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_ReadInBranchOfDeviceFunction_SeparatesTheIterations() =>
        RunStep(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchReadInBranchOfDeviceFunctionKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReadInBranchOfLocalFunction_SeparatesTheIterations() =>
        RunStep(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchReadInBranchOfLocalFunctionKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReadInBranchThroughTwoDeviceFunctions_SeparatesTheIterations() =>
        RunStep(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchReadInBranchThroughTwoDeviceFunctionsKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReadInBranchOfNoInliningDeviceFunction_SeparatesTheIterations() =>
        RunStep(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchReadInBranchOfNoInliningDeviceFunctionKernel(output, blockDimX: 32));

    // Both loops tell the lanes apart: the kernel loop passes its iteration, and the loop of the called function narrows it
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReadInBranchOfDeviceFunctionCalledInLoopOfLoopingCaller_SeparatesTheIterationsOfBothLoops() =>
        RunStep(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchReadInBranchOfDeviceFunctionCalledInLoopOfLoopingCallerKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_DeviceFunctionCalledOutsideLoops_KeepsEveryLane() =>
        RunExact(64,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchDeviceFunctionCalledOutsideLoopsKernel(output, blockDimX: 32),
            PerLane(static _ => true, EveryLane).Concat(PerLane(static _ => true, EveryLane)).ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReadsOutsideLoopsInKernel_KeepEveryLane() =>
        RunExact(64,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchActiveMaskOutsideLoopsKernel(output, blockDimX: 32),
            PerLane(static _ => true, EveryLane).Concat(PerLane(static _ => true, EveryLane)).ToArray());
}
