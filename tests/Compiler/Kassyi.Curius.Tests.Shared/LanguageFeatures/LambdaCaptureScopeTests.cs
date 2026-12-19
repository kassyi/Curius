#nullable enable
using Kassyi.Curius.Tests.Shared.Syntax;

namespace Kassyi.Curius.Tests.Shared.LanguageFeatures;

/// <summary>
/// A lambda that stays in the scope of the variables it captures sees every write to them, as in C#, and the output of
/// such a lambda does not change when the capture of a kept lambda is copied. The expected values come from the same C#
/// run on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class LambdaCaptureScopeTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CapturedLocalWrittenAfterLambda_CalledInScope_SeesTheWrite(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.WrittenAfterLambdaCalledInScope);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchWrittenAfterLambdaCalledInScopeKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: t + 5
        Assert.Equal(5, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaWritesCapturedLocal_CalledInScope_ChangesTheLocal(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.LambdaWritesCapturedLocal);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchLambdaWritesCapturedLocalKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: t + 2
        Assert.Equal(2, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableCapture_CalledInIteration_ReadsItsIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.ForeachVariableCalledInIteration);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchForeachVariableCalledInIterationKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: the last element, 50
        Assert.Equal(50, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaReturningLambda_CapturedParameterOfTheOuterCall_ReadsTheValueAtCapture(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.LambdaReturningLambda);

        Run(managed, () => LambdaCaptureScopeKernels.LaunchLambdaReturningLambdaKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: (3 + 0) * 10 + 5
        Assert.Equal(35, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaReturningLambda_OuterMethodLocalWrittenLater_SeesTheWrite(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.LambdaReturningLambdaWrittenLater);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchLambdaReturningLambdaWrittenLaterKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: 5 + t
        Assert.Equal(5, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StackArrayCapture_LambdaReturnedFromLambda_ReadsTheArray(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.NestedReturnedLambdaOfStackArray);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchNestedReturnedLambdaOfStackArrayKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(5, output[5]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ParameterCapture_LambdaReturnedByInnerLocalFunction_KeepsTheValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.LambdaOfInnerLocalFunction);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchLambdaOfInnerLocalFunctionKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(5070, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ParameterCapture_HeldLambdaReturnedByInnerLocalFunction_KeepsTheValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.HeldLambdaOfInnerLocalFunction);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchHeldLambdaOfInnerLocalFunctionKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(5070, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ParameterCapture_LambdaReturnedThroughTwoLocalFunctions_KeepsTheValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.LambdaThroughTwoLocalFunctions);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchLambdaThroughTwoLocalFunctionsKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(5070, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ParameterCapture_WrittenBeforeTheReturnedLambda_KeepsTheWrittenValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.ParameterWrittenBeforeReturnedLambda);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchParameterWrittenBeforeReturnedLambdaKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(6071, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaArgument_OtherCallCapturesWrittenVariable_KeepsTheReturnedLambda(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.PassThroughOfOtherLambda);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchPassThroughOfOtherLambdaKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(15080, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaArgument_OtherCallCapturesStackArray_KeepsTheReturnedLambda(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.PassThroughOfStackArrayLambda);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchPassThroughOfStackArrayLambdaKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(5070, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void DelegateByReference_ReturnedByTheCallee_KeepsTheValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.InArgumentHandedOn);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchInArgumentHandedOnKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(5070, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void DelegateByReference_CalledByLambdaOfTheCallee_KeepsTheValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.InArgumentInClosure);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchInArgumentInClosureKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(6071, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void DelegateByReference_ReturnedFromRefLocal_KeepsTheValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.RefLocalDelegate);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchRefLocalDelegateKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(5070, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void DelegateByReference_ReturnedFromRefReadonlyLocal_KeepsTheValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureScopeKernels.RefReadonlyLocalDelegate);

        Run(managed,
            () => LambdaCaptureScopeKernels.LaunchRefReadonlyLocalDelegateKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle
        Assert.Equal(5070, output[0]);
    }

    private static int[] HostValues(Func<int, int> function)
    {
        var values = new int[ThreadCount];
        for (int t = 0; t < values.Length; t++)
        {
            values[t] = function(t);
        }

        return values;
    }
}
