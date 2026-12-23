using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// An <c>in</c> argument that names a member of a packed struct at an offset its alignment does not divide is passed as
/// an aligned copy when the callee only reads it (#877): the values are what C# gives, and CUDA does not fault.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
public class UnalignedInArgumentTests
{
    private const int Count = 4;

    private static InPacked[] NewItems() =>
        Enumerable.Range(1, Count)
            .Select(static i => new InPacked { Tag = 255, Value = i, Wide = new InWide { High = i + 4, Low = i + 1 } })
            .ToArray();

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InArgumentKernel_UnalignedMembers_GivesTheCSharpValues()
    {
        var items = NewItems();
        var result = new int[3 * Count];

        UnalignedInArgumentKernels.LaunchInArgumentKernel(items, result, blockDimX: Count);

        Assert.Equal([2, 4, 6, 8, 2, 4, 6, 8, 125, 236, 347, 458], result);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InArgumentAcrossABarrierKernel_UnalignedMembers_GivesTheCSharpValues()
    {
        var items = NewItems();
        var result = new int[Count];

        UnalignedInArgumentKernels.LaunchInArgumentAcrossABarrierKernel(items, result, blockDimX: Count);

        // Twice(3) + 6 + 30 + 300 for the first thread, which reads the second item
        Assert.Equal([342, 455, 568, 229], result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void NaturalOffsetKernel_AlignedFieldsOfAPackedStruct_AreWrittenThroughTheReference()
    {
        var items = Enumerable.Range(0, Count).Select(static i => new PackedTriple { X = i, Y = i + 1, Z = i + 2 })
            .ToArray();

        UnalignedInArgumentKernels.LaunchNaturalOffsetKernel(items, blockDimX: Count);

        Assert.Equal([(0f, 6f, 4f), (1f, 7f, 6f), (2f, 8f, 8f), (3f, 9f, 10f)],
            items.Select(static item => (item.X, item.Y, item.Z)));
    }
}
