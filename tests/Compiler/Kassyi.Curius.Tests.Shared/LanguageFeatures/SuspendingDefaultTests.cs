#nullable enable
using Kassyi.Curius.Tests.Shared.Syntax;

namespace Kassyi.Curius.Tests.Shared.LanguageFeatures;

/// <summary>
/// The default value of an optional parameter that a call omits, in a device function that reaches a barrier, on the
/// managed path and on the native path of the project: the expected values are the C# arithmetic of the functions.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class SuspendingDefaultTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SuspendingCall_OmitsStringDefault_Runs(bool managed)
    {
        var output = Sentinel();
        // The omitted defaults are "abc" (length 3) and null (+1000); the written ones "hello" (5) and "xy" (2)
        var expected = new int[ThreadCount];
        for (var t = 0; t < ThreadCount; t++)
        {
            expected[t] = (t + 30 + 1000) + (t + 50 + 2);
        }

        Run(managed, () => SuspendingDefaultKernels.LaunchStringDefaultKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SuspendingCall_OmitsNullableEnumDefault_Runs(bool managed)
    {
        var output = Sentinel();
        // The omitted defaults are Monday (1, so +10) and null (+0); the written ones Friday (5, so +50) and Sunday (+100)
        var expected = new int[ThreadCount];
        for (var t = 0; t < ThreadCount; t++)
        {
            expected[t] = (t + 10) + (t + 50 + 100);
        }

        Run(managed, () => SuspendingDefaultKernels.LaunchNullableEnumDefaultKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    // An output slot that a kernel never writes must not look like an expected value
    private static int[] Sentinel()
    {
        var result = new int[ThreadCount];
        Array.Fill(result, int.MaxValue);
        return result;
    }
}
