using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// The loop variable of a <c>foreach (ref ...)</c> over an inline array of a packed struct is a reference to an element
/// at an offset its alignment does not divide.
/// </summary>
/// <remarks>
/// [WHY] Only on CUDA: the managed copy of this loop does not compile (CS1510, #3170), so it cannot be one of the
/// <c>UnalignedReferenceScenarios</c> that every path runs.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
public class UnalignedReferenceForEachTests
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void UnalignedReference_ForEachByReference_WritesEveryElement()
    {
        var items = new RefPacked[4];
        for (var i = 0; i < items.Length; i++)
        {
            for (var k = 0; k < 3; k++)
            {
                items[i].Cells[k] = (100 * i) + k;
            }
        }

        UnalignedReferenceForEachKernels.LaunchForEachKernel(items, blockDimX: 4);

        var cells = items.SelectMany(static item => new[] { item.Cells[0], item.Cells[1], item.Cells[2] });
        Assert.Equal([11, 12, 13, 111, 112, 113, 211, 212, 213, 311, 312, 313], cells);
    }
}
