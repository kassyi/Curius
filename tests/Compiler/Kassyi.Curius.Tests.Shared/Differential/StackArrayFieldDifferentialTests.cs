#nullable enable
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// An int that is passed by reference carries no reference to a stack array, also when it is a field beside a pointer
/// into one, so the pointer computed from it may be returned. Every path gives the value the C# definition gives.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class StackArrayFieldDifferentialTests
{
    private const int FormCount = 6;

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(40)]
    [Scenario(TestScenario.Boundary)]
    public void FieldByReference_PointerIntoCallerData_IsReadAfterTheStackArrayEnds(int blockDimX)
    {
        var data = Enumerable.Range(0, blockDimX).Select(static i => i * 7 + 3).ToArray();
        var expected = Enumerable.Range(0, blockDimX * FormCount).Select(i => data[i / FormCount]).ToArray();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var result = new int[blockDimX * FormCount];
            path.Run(() => StackArrayFieldDifferentialKernels.LaunchFieldByReferenceKernel(
                data, result, gridDimX: 1, blockDimX: (uint)blockDimX));
            Assert.True(expected.SequenceEqual(result),
                $"{path.Name} {blockDimX}: expected [{string.Join(",", expected)}], got [{string.Join(",", result)}]");
        }
    }
}
