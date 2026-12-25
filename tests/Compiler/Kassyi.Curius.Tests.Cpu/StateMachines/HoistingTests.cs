#pragma warning disable CS0219
using System;
using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Lowering;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Generators.StateMachines;

public class HoistingTests : StateMachineTestBase
{
    [Fact]
    [Category(TestCategory.Compiler)]
    public Task Hoist_VariablesAcrossBarrier() => VerifyHoist(() =>
    {
        int a = 1;
        int b = 2; // Conservatively hoisted because its syntactic block overlaps the barrier.
        Gpu.SyncThreads();
        int c = a + 3; // 'a' is hoisted (accessed via ctx->a), 'c' is kept local.
    });

    // UsingDeclarationScopes leaves no using declaration for the hoister. One that crosses a split point would become an
    // assignment to the frame, which disposes nothing, so the hoister refuses it
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public void Hoist_UsingDeclarationAcrossBarrier_Throws()
    {
        var block = TestSyncAnnotator.Annotate((BlockSyntax)SyntaxFactory.ParseStatement(
            "{ using var a = Open(); Gpu.SyncThreads(); a.Use(); }"));

        var failure = Assert.Throws<InvalidOperationException>(() => new ContextHoister().Hoist(block));

        Assert.Contains("lose its Dispose", failure.Message, StringComparison.Ordinal);
    }

    // Read is called before the using declaration and assigns a pattern variable of its scope, which cannot be declared
    // in front of the call. The declaration would dispose too late once the loop is flattened, so the pass refuses it
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public void Rewrite_EarlierCallSharesPatternVariableInSplitLoop_Throws()
    {
        var block = ParseSharedPattern("Gpu.SyncThreads(); ");

        var failure = Assert.Throws<InvalidOperationException>(
            () => new UsingDeclarationScopes(null, movesFunctions: true).Rewrite(block));

        Assert.Contains("called before a using declaration", failure.Message, StringComparison.Ordinal);
    }

    // The same loop without a barrier stays as it is written, and so does its using declaration
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void Rewrite_EarlierCallSharesPatternVariableWithoutSplit_KeepsTheDeclaration()
    {
        var block = ParseSharedPattern("");

        var rewritten = new UsingDeclarationScopes(null, movesFunctions: true).Rewrite(block);

        Assert.True(rewritten.IsEquivalentTo(block));
    }

    // Read is called before the using declaration and captures its resource, with a barrier in the scope. The analyzer
    // reports that barrier, so the pass writes the statement instead of a second, internal error
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void Rewrite_EarlierCallSharesResourceOfSplitScope_WritesTheStatement()
    {
        var block = TestSyncAnnotator.Annotate((BlockSyntax)SyntaxFactory.ParseStatement(
            "{ while (More()) { Read(); using var a = Open(); Gpu.SyncThreads(); void Read() { Use(a); } } }"));

        var rewritten = new UsingDeclarationScopes(null, movesFunctions: true).Rewrite(block);

        var scope = Assert.Single(rewritten.DescendantNodes().OfType<UsingStatementSyntax>());
        Assert.True(BarrierHelper.ContainsPhaseBarrier(scope.Statement));
        Assert.DoesNotContain(
            rewritten.DescendantNodes().OfType<LocalDeclarationStatementSyntax>(),
            static declaration => declaration.UsingKeyword.RawKind != 0);
    }

    private static BlockSyntax ParseSharedPattern(string barrier) =>
        TestSyncAnnotator.Annotate((BlockSyntax)SyntaxFactory.ParseStatement(
            "{ while (More()) { " + barrier + "Read(7); using var a = Open(); if (Next() is int p) { Use(p); } " +
            "void Read(int v) { p = v; } } }"));
}
