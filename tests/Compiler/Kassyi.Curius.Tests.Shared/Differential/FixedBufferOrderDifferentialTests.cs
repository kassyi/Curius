#nullable enable
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// C# reads the arguments of a call in the written order, so a struct that one of them passes by value has the elements
/// of its fixed-size buffer that the arguments before it wrote, and not those that the later ones write.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class FixedBufferOrderDifferentialTests
{
    // mutant: LocationEffects.AddElement without the fixed-size buffer -> WriteFirst is 50 and ReadFirst 99 (native)
    // mutant: AliasedVariables.Collect without the fixed-size buffer -> ThroughAPointer is 91 (native)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ElementWrittenByAnArgument_StructPassedByAnother_FollowsTheWrittenOrder()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var o = new int[FixedBufferOrderKernels.FormCount];
            path.Run(() => FixedBufferOrderKernels.LaunchFixedBufferOrderKernel(o, 5, gridDimX: 1, blockDimX: 1));
            Assert.True(o.SequenceEqual([55, 59, 51, 51, 59, 566]), $"{path.Name}: {string.Join(", ", o)}");
        }
    }
}
