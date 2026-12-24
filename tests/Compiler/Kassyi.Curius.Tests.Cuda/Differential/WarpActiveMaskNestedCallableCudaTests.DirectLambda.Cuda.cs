#nullable enable
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Cuda.Differential;

// A lambda that is held in a local and only called through it gets the iteration of its caller, as a local function does:
// a read in it holds no lane of another iteration of the loop that calls it
public partial class WarpActiveMaskNestedCallableCudaTests
{
    // The slots 3 to 5 hold the lanes of one iteration of the for loop, which may reach the read one by one. Every other slot
    // is read by the lanes together and is exact
    private const int DirectLambdaRuleFrom = 96;

    private static void RunDirectLambda(System.Action<uint[]> launch) =>
        RunAgainstRule(256, launch, GotoLoopMasks(), DirectLambdaRuleFrom, GotoLoopRuleTo);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_LambdaCalledInLoop_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchLambdaCalledInLoopKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_BlockLambdaCalledInLoop_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBlockLambdaCalledInLoopKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaCalledThroughInvoke_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchLambdaInvokedInLoopKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaWithParameterCalledInLoop_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchLambdaWithParameterCalledInLoopKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AnonymousMethodCalledInLoop_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchAnonymousMethodCalledInLoopKernel(output, blockDimX: 32));

    // The read after the loops (slot 6) is not exact here: nvcc sets no convergence point at the exit of this loop, so the
    // lanes of the two passes reach it apart, and __activemask() holds only the lanes that execute it together
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaCalledTwiceInOneExpression_SeparatesTheIterationsOfTheCaller() =>
        RunAgainstRule(256,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchLambdaTwiceInOneExpressionKernel(output, blockDimX: 32),
            GotoLoopMasks(), DirectLambdaRuleFrom, GotoLoopRuleTo + 32);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaCalledThroughLocalFunction_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchLambdaCalledThroughLocalFunctionKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaCalledByLambda_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchNestedDirectLambdasKernel(output, blockDimX: 32));

    // The lambda returns the mask of the last iteration of its own loop: an even lane runs one iteration with the lanes
    // of its call, an odd lane runs a second one with the odd lanes of its call
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaWithBranchingLoopCalledInLoop_SeparatesTheIterationsOfBothLoops() =>
        RunAgainstRule(256,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchLambdaWithBranchingLoopCalledInLoopKernel(output, blockDimX: 32),
            ExpectedForLoopInCallee(), 0, 224);

    // The call is copied by the compiler: into the branches of a conditional expression, with the body of a foreach over an
    // iterator, and with a statement of a Gpu.SyncGrid body that holds a return
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaCalledInConditionalExpression_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchLambdaCalledInConditionalKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaCalledInLoopInForEachBody_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchLambdaCalledInLoopInForEachBodyKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaCalledInLoopInCopiedSyncGridBody_SeparatesTheIterationsOfTheCaller() =>
        RunDirectLambda(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchLambdaCalledInLoopInCopiedSyncGridBodyKernel(output, 1, gridDimX: 1, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_FormsOfADirectLambda_ReturnTheLanesOfTheCall() =>
        RunExact(256,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchDirectLambdaFormsKernel(output, blockDimX: 32),
            Enumerable.Range(0, 8).SelectMany(static _ => PerLane(static t => (t & 3) == 1, 0x22222222u)).ToArray());

    // A returned closure must not read the hidden parameter of the function that made it, and a delegate passes none
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaCalledByStoredCallers_ReturnsTheLanesOfTheCall() =>
        RunExact(128,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchLambdaCalledByStoredCallersKernel(output, blockDimX: 32),
            Enumerable.Range(0, 4).SelectMany(static _ => PerLane(static t => (t & 3) == 1, 0x22222222u)).ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ClosureReturnedByLambda_ReturnsTheLanesOfTheCall() =>
        RunExact(64,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchClosureReturnedByLambdaKernel(output, blockDimX: 32),
            Enumerable.Range(0, 2).SelectMany(static _ => PerLane(static t => (t & 3) == 1, 0x22222222u)).ToArray());
}
