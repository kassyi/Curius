#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analysis;

/// <summary>
/// A local that a pattern declares holds the value the pattern tests: thread-variant for the thread index, uniform for a
/// kernel argument, and thread-variant for a value read through a body (a property with a body, a list). Roslyn keeps a
/// pattern as one operation and records no assignment, so without a row for it the local would read as it was never
/// written. Kernels accept only <c>x is T v</c>, so the other forms are run through the analysis directly.
/// </summary>
[Category(TestCategory.Compiler)]
public class UniformityPatternDesignationTests
{
    private const string TestCase = "Analysis/UniformityPatternCases.cs";

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("DeclarationVariantKernel")]
    [InlineData("VarVariantKernel")]
    [InlineData("PropertyVariantKernel")]
    [InlineData("PositionalVariantKernel")]
    [InlineData("SwitchStatementVariantKernel")]
    [InlineData("SwitchExpressionVariantKernel")]
    public void PatternLocal_TestedValueIsTheThreadIndex_IsThreadVariant(string kernel)
    {
        Assert.Equal(ThreadVariance.Block, VarianceOfPatternLocal(kernel));
    }

    // The cost guard: a value that is the same in every thread keeps the local uniform
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("DeclarationUniformKernel")]
    [InlineData("VarUniformKernel")]
    [InlineData("PropertyUniformKernel")]
    [InlineData("PositionalUniformKernel")]
    [InlineData("SwitchStatementUniformKernel")]
    [InlineData("SwitchExpressionUniformKernel")]
    public void PatternLocal_TestedValueIsAKernelArgument_StaysUniform(string kernel)
    {
        Assert.Equal(ThreadVariance.Uniform, VarianceOfPatternLocal(kernel));
    }

    // The property runs a body and the list reads elements: what they give is not the value that was tested
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("PropertyWithBodyUniformKernel")]
    [InlineData("ListUniformKernel")]
    public void PatternLocal_ReadThroughABodyOrAList_IsThreadVariant(string kernel)
    {
        Assert.Equal(ThreadVariance.Block, VarianceOfPatternLocal(kernel));
    }

    // The variance of the read of m, the only read of it in the kernel
    private static ThreadVariance VarianceOfPatternLocal(string kernel)
    {
        var (uniformity, method) = Analyze(kernel);
        var read = method.DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Single(static name => name.Identifier.ValueText == "m");

        return uniformity.GetVariance(read);
    }

    private static (UniformityAnalysis Uniformity, MethodDeclarationSyntax Method) Analyze(string kernel)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));
        var tree = compilation.SyntaxTrees.Single();
        var model = compilation.GetSemanticModel(tree);
        var method = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == kernel);

        Assert.True(new MethodFlowGraph(model, method).TryGetUniformity(out var uniformity));
        return (uniformity, method);
    }
}
