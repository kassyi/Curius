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

    // UsingDeclarationScopes leaves no using declaration for the hoister. One that crosses a split point would become
    // an assignment to the frame, which disposes nothing, so the hoister refuses it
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

    // Read is called before the using declaration and assigns a local of its scope, which the pass cannot declare in
    // front of the call: a body without a semantic model gives it no type. The declaration would dispose too late once
    // the loop is flattened, so the pass refuses it
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public void Rewrite_EarlierCallSharesUnmovableLocalInSplitLoop_Throws()
    {
        var block = ParseSharedLocal("Gpu.SyncThreads(); ");

        var failure = Assert.Throws<InvalidOperationException>(
            () => new UsingDeclarationScopes(null, movesFunctions: true, new LoweringTempNames()).Rewrite(block));

        Assert.Contains("called before a using declaration", failure.Message, StringComparison.Ordinal);
    }

    // The same loop without a barrier stays as it is written, and so does its using declaration
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void Rewrite_EarlierCallSharesUnmovableLocalWithoutSplit_KeepsTheDeclaration()
    {
        var block = ParseSharedLocal("");

        var rewritten = new UsingDeclarationScopes(null, movesFunctions: true, new LoweringTempNames()).Rewrite(block);

        Assert.True(rewritten.IsEquivalentTo(block));
    }

    // Read is called before the using declaration and captures its resource, which C# allows only for a call that never
    // runs. The analyzer reports it, so the pass writes the statement instead of a second, internal error
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void Rewrite_EarlierCallSharesResource_WritesTheStatement()
    {
        var block = TestSyncAnnotator.Annotate((BlockSyntax)SyntaxFactory.ParseStatement(
            "{ while (More()) { Gpu.SyncThreads(); Read(); using var a = Open(); Work(); void Read() { Use(a); } } }"));

        var rewritten = new UsingDeclarationScopes(null, movesFunctions: true, new LoweringTempNames()).Rewrite(block);

        Assert.Single(rewritten.DescendantNodes().OfType<UsingStatementSyntax>());
        Assert.DoesNotContain(
            rewritten.DescendantNodes().OfType<LocalDeclarationStatementSyntax>(),
            static declaration => declaration.UsingKeyword.RawKind != 0);
    }

    // Read assigns a stack array of the scope, which CURI0091 reports, so the pass writes the statement here as well
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void Rewrite_EarlierCallAssignsStackArray_WritesTheStatement()
    {
        var block = TestSyncAnnotator.Annotate((BlockSyntax)SyntaxFactory.ParseStatement(
            "{ while (More()) { Gpu.SyncThreads(); Read(Next()); using var a = Open(); int[] p = { 1, 2 }; Use(p); " +
            "void Read(int[] v) { p = v; } } }"));

        var rewritten = new UsingDeclarationScopes(null, movesFunctions: true, new LoweringTempNames()).Rewrite(block);

        Assert.Single(rewritten.DescendantNodes().OfType<UsingStatementSyntax>());
    }

    // The managed copy declares the constant where the tree has it, so the function in front of the scope needs it
    // there too; the C++ writes its value, and a run cannot tell the difference
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void Rewrite_LabeledConstantOfFunctionCalledBeforeUsing_DeclaresItInFrontOfTheScope()
    {
        var block = TestSyncAnnotator.Annotate((BlockSyntax)SyntaxFactory.ParseStatement(
            "{ Gpu.SyncThreads(); Read(); using var a = Open(); if (More()) goto Next; Work(); " +
            "Next: const int Digit = 6; void Read() { Use(Digit); } }"));

        var rewritten = new UsingDeclarationScopes(null, movesFunctions: true, new LoweringTempNames()).Rewrite(block);

        var scope = Assert.Single(rewritten.DescendantNodes().OfType<UsingStatementSyntax>());
        Assert.Single(rewritten.Statements.OfType<LocalDeclarationStatementSyntax>(), static s => s.IsConst);
        Assert.IsType<EmptyStatementSyntax>(
            Assert.Single(scope.DescendantNodes().OfType<LabeledStatementSyntax>()).Statement);
    }

    private static BlockSyntax ParseSharedLocal(string barrier) =>
        TestSyncAnnotator.Annotate((BlockSyntax)SyntaxFactory.ParseStatement(
            "{ while (More()) { " + barrier + "Read(Next()); using var a = Open(); int p = Next(); Use(p); " +
            "void Read(int v) { p = v; } } }"));
}
