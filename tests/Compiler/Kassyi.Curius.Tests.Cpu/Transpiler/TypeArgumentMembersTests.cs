using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// The two walks of <c>TypeArgumentMembers</c>: the one over the definitions, which takes over when the constructions
/// are too many, finds every member that the one over the constructions finds.
/// </summary>
[Category(TestCategory.Compiler)]
public class TypeArgumentMembersTests
{
    private static HashSet<string> Find(BlockSyntax? block, ArrowExpressionClauseSyntax? arrow, Compilation compilation,
        int budget)
    {
        SyntaxNode? body = block is null ? arrow?.Expression : block;
        Assert.NotNull(body);
        var calls = ImmutableArray.CreateBuilder<CalleeSite>();
        DirectCallees.AddBodyCalls([body], TypeArgumentMap.None, compilation, calls);
        var uses = ImmutableArray.CreateBuilder<ManagedMemberUse>();
        foreach (var call in calls)
        {
            if (call.Callee.MethodKind != MethodKind.LocalFunction)
            {
                uses.Add(new ManagedMemberUse(call.Callee.GetConstructedReducedFrom() ?? call.Callee,
                    ManagedMemberUseKind.Other, call.Site));
            }
        }

        var own = uses.Count;
        TypeArgumentMembers.AddTo(uses, calls, compilation, budget);
        return uses.Skip(own)
            .Where(static use => use.Kind != ManagedMemberUseKind.Endless)
            .Select(static use => use.Site.SpanStart + " " + use.Definition.ToDisplayString())
            .ToHashSet(StringComparer.Ordinal);
    }

    // mutant: TypeArgumentMembers.cs:Follow without `AddArgumentsOf(type)`
    // mutant: TypeArgumentMembers.cs:AddStruct without the targets
    // mutant: TypeArgumentMembers.cs:AddArgument without `AddArgumentsOf(named)`
    // mutant: TypeArgumentMembers.cs:AddArgument does not hand on the structs that the source has already
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("HiddenForms.cu.cs")]
    [InlineData("HostMembers.cu.cs")]
    [InlineData("EndlessTypeArguments.cu.txt")]
    [InlineData("TypeArgumentFlow.cu.cs")]
    public void DefinitionWalk_OfAnyBody_FindsWhatTheConstructionsRun(string testCase)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase($"Analyzers/ManagedMemberCopy_{testCase}"));
        var found = 0;
        foreach (var method in compilation.SyntaxTrees.First().GetRoot().DescendantNodes()
                     .OfType<MethodDeclarationSyntax>())
        {
            if (method.Body is null && method.ExpressionBody is null)
            {
                continue;
            }

            var constructions = Find(method.Body, method.ExpressionBody, compilation, int.MaxValue);
            var definitions = Find(method.Body, method.ExpressionBody, compilation, 0);

            Assert.Superset(constructions, definitions);
            found += constructions.Count;
        }

        // The case reaches the walks at all
        Assert.True(found > 0);
    }

    // A struct in the type arguments counts only where a constraint lets its member run
    // mutant: TypeArgumentMembers.cs:AddStruct without the check of a reached owner
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void DefinitionWalk_OfTypeWithoutReachedMember_AddsNothing()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_TypeArgumentFlow.cu.cs"));
        var method = compilation.SyntaxTrees.First().GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(static m => m.Identifier.Text == "Unreached");

        var definitions = Find(method.Body, method.ExpressionBody, compilation, 0);

        Assert.DoesNotContain(definitions, static member => member.Contains("Last.K", StringComparison.Ordinal));
    }
}
