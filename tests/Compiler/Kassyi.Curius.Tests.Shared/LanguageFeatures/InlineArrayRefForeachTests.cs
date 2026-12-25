using Xunit;

namespace Kassyi.Curius.Tests.Shared.LanguageFeatures;

/// <summary>
/// <c>foreach (ref ...)</c> over an inline array of an array element, a <c>ref</c> local, a span element, a pointer, a
/// <c>ref</c> parameter and a field of <c>this</c> writes the elements where they lie, on the build's own path. The
/// managed fallback runs the same kernels in <c>InlineArrayRefForeachManagedTests</c>.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
public class InlineArrayRefForeachTests
{
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(InlineArrayRefForeachScenarios.Kernels), MemberType = typeof(InlineArrayRefForeachScenarios))]
    public void RefForeach_InlineArrayAtALocation_WritesTheElementsInPlace(string kernel) =>
        InlineArrayRefForeachScenarios.Run(kernel, static launch => launch());
}
