using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.LanguageFeatures;

/// <summary>The kernels of <see cref="InlineArrayRefForeachTests"/> on the managed fallback, which runs the C# body.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Collection(TestCollections.GlobalStateSequential)]
public class InlineArrayRefForeachManagedTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(InlineArrayRefForeachScenarios.Kernels), MemberType = typeof(InlineArrayRefForeachScenarios))]
    public void RefForeach_ManagedExecution_WritesTheElementsInPlace(string kernel) =>
        InlineArrayRefForeachScenarios.Run(kernel, ManagedKernelRun.Run);
}
