#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Building;
using Kassyi.Curius.Compiler.Ir.Statements;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

[Category(TestCategory.Compiler)]
public class IrJumpTests
{
    private const string JumpsType = "IrJumpCases.Jumps";

    private static Compilation Compilation => IrTestCases.Compile(IrTestCases.JumpCases);

    private static IrMethod Build(string name) => IrTestCases.Build(IrTestCases.JumpCases, JumpsType, name);

    private static IrNode[] Descendants(IrNode root) =>
        [root, .. IrNodeChildren.Of(root).SelectMany(Descendants)];

    private static T[] All<T>(IrMethod method) where T : IrNode => Descendants(method.Body).OfType<T>().ToArray();

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Build_Jump_TargetsLoopLabels()
    {
        var breakMethod = Build("BreakInFor");
        var @for = Assert.Single(All<IrFor>(breakMethod));
        var @break = Assert.Single(All<IrJump>(breakMethod));
        Assert.Same(@for.ExitLabel, @break.Target);
        Assert.Equal(IrJumpKind.Break, @break.Kind);

        var nestedMethod = Build("ContinueInNestedLoops");
        var outer = Assert.Single(All<IrFor>(nestedMethod));
        var inner = Assert.Single(All<IrWhile>(nestedMethod));
        var innerJump = Assert.Single(Descendants(inner.Body).OfType<IrJump>());
        Assert.Same(inner.ContinueLabel, innerJump.Target);
        Assert.Equal(IrJumpKind.Continue, innerJump.Kind);
        var outerJump = Assert.Single(All<IrJump>(nestedMethod), jump => jump != innerJump);
        Assert.Same(outer.ContinueLabel, outerJump.Target);
        Assert.NotSame(outer.ContinueLabel, inner.ContinueLabel);
        Assert.Empty(IrInvariants.Verify(nestedMethod, Compilation));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Build_BreakToAnOuterLoop_StaysOpaque()
    {
        var method = Build("BreakOuter");

        Assert.Empty(All<IrJump>(method));
        var opaque = Assert.Single(All<IrOpaqueStatement>(method));
        Assert.Equal(IrOpaqueReason.UnsupportedShape, opaque.Reason);
        Assert.IsType<BreakStatementSyntax>(opaque.Syntax);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("BreakInSwitchInLoop")]
    [InlineData("GotoCase")]
    public void Build_Jump_UnownedTarget_StaysOpaque(string name)
    {
        var method = Build(name);

        Assert.Empty(All<IrJump>(method));
        var opaque = Assert.Single(All<IrOpaqueStatement>(method));
        Assert.IsType<SwitchStatementSyntax>(opaque.Syntax);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Build_ForwardGoto_FindsThePreRegisteredLabel()
    {
        var method = Build("ForwardGoto");
        var jump = Assert.Single(All<IrJump>(method));
        var labeled = Assert.Single(All<IrLabeledStatement>(method));

        Assert.Same(labeled.Label, jump.Target);
        Assert.Equal(IrJumpKind.GoTo, jump.Kind);
        Assert.Equal(IrLabelKind.User, jump.Target.Kind);
        Assert.Equal(labeled.Source, jump.Target.Source);
        Assert.Empty(IrInvariants.Verify(method, Compilation));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("BreakAfterUsingDeclaration")]
    [InlineData("BreakAfterLabeledUsingDeclaration")]
    [InlineData("BreakAfterChainedLabeledUsingDeclaration")]
    [InlineData("GotoOutOfUsingBlock")]
    public void Build_JumpOutOfDisposeScope_StaysOpaque(string name)
    {
        var method = Build(name);

        Assert.Empty(All<IrJump>(method));
        var opaque = Assert.Single(All<IrOpaqueStatement>(method),
            static o => o.Syntax is BreakStatementSyntax or GotoStatementSyntax);
        Assert.Equal(IrOpaqueReason.UnsupportedShape, opaque.Reason);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("UsingDeclarationAfterBreak")]
    [InlineData("BreakInUnsafe")]
    public void Build_JumpInsideItsScope_IsAJump(string name)
    {
        var method = Build(name);
        var loop = Assert.Single(All<IrLoop>(method));

        var jump = Assert.Single(All<IrJump>(method));
        Assert.Same(loop.ExitLabel, jump.Target);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Build_BreakInChecked_StaysInTheOpaqueBlock()
    {
        var method = Build("BreakInChecked");

        Assert.Empty(All<IrJump>(method));
        var opaque = Assert.Single(All<IrOpaqueStatement>(method));
        Assert.IsType<CheckedStatementSyntax>(opaque.Syntax);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("BreakInChecked", true)]
    [InlineData("BreakInUnchecked", false)]
    [InlineData("BreakInUnsafe", false)]
    [InlineData("BreakAfterUsingDeclaration", true)]
    [InlineData("BreakAfterLabeledUsingDeclaration", true)]
    [InlineData("BreakAfterChainedLabeledUsingDeclaration", true)]
    [InlineData("UsingDeclarationAfterBreak", false)]
    [InlineData("BreakInFor", false)]
    public void Build_JumpOutOfDisposeScope_Pins(string name, bool leaves)
    {
        var compilation = Compilation;
        var symbol = IrTestCases.FindMethod(compilation, JumpsType, name);
        var declaration = (MethodDeclarationSyntax)symbol.DeclaringSyntaxReferences[0].GetSyntax();
        var model = compilation.GetSemanticModel(declaration.SyntaxTree);
        var breakSyntax = declaration.DescendantNodes().OfType<BreakStatementSyntax>().Single();
        var forSyntax = declaration.DescendantNodes().OfType<ForStatementSyntax>().Single();

        var branch = Assert.IsAssignableFrom<IBranchOperation>(model.GetOperation(breakSyntax));
        var owner = Assert.IsAssignableFrom<IForLoopOperation>(model.GetOperation(forSyntax));

        Assert.Equal(leaves, IrJumpScopes.LeavesDisposeScope(branch, owner, compilation));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void LeavesDisposeScope_GotoFromABlockWithAUsingDeclaration_Leaves()
    {
        var compilation = Compilation;
        var symbol = IrTestCases.FindMethod(compilation, JumpsType, "GotoOutOfUsingBlock");
        var declaration = (MethodDeclarationSyntax)symbol.DeclaringSyntaxReferences[0].GetSyntax();
        var model = compilation.GetSemanticModel(declaration.SyntaxTree);
        var gotoSyntax = declaration.DescendantNodes().OfType<GotoStatementSyntax>().Single();
        var labelSyntax = declaration.DescendantNodes().OfType<LabeledStatementSyntax>().Single();

        var branch = Assert.IsAssignableFrom<IBranchOperation>(model.GetOperation(gotoSyntax));
        var owner = Assert.IsAssignableFrom<ILabeledOperation>(model.GetOperation(labelSyntax));

        Assert.True(IrJumpScopes.LeavesDisposeScope(branch, owner, compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Build_Labeled_EmptyAndStatement()
    {
        var emptyMethod = Build("LabeledEmpty");
        var empty = Assert.Single(All<IrLabeledStatement>(emptyMethod));
        Assert.Null(empty.Statement);
        Assert.Same(empty.Label, Assert.Single(All<IrJump>(emptyMethod)).Target);
        Assert.Empty(All<IrOpaqueStatement>(emptyMethod));
        Assert.Contains("End: ;", IrTestCases.PrintLf(emptyMethod), StringComparison.Ordinal);

        var statementMethod = Build("LabeledStatement");
        var labeled = Assert.Single(All<IrLabeledStatement>(statementMethod));
        Assert.IsType<IrExpressionStatement>(labeled.Statement);
        Assert.Same(labeled.Label, Assert.Single(All<IrJump>(statementMethod)).Target);
        Assert.Empty(IrInvariants.Verify(statementMethod, Compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Build_Labels_Chain()
    {
        var method = Build("LabelChain");
        var a = Assert.IsType<IrLabeledStatement>(method.Body.Statements[0]);
        var b = Assert.IsType<IrLabeledStatement>(a.Statement);
        Assert.Equal("A", a.Label.Name);
        Assert.Equal("B", b.Label.Name);

        var targets = All<IrJump>(method).Select(static jump => jump.Target).ToArray();
        Assert.Equal(2, targets.Length);
        Assert.Contains(a.Label, targets);
        Assert.Contains(b.Label, targets);
        Assert.Empty(IrInvariants.Verify(method, Compilation));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Verify_GotoIntoASiblingBlock_ReportsI32()
    {
        var method = Build("LabeledStatement");
        var labeled = Assert.IsType<IrLabeledStatement>(method.Body.Statements[0]);
        var hidden = new IrBlock([labeled], [], labeled.Source);

        var broken = new IrMethod(method.Symbol, method.Parameters, method.This,
            new IrBlock(method.Body.Statements.SetItem(0, hidden), method.Body.Locals, method.Body.Source),
            method.Source);

        Assert.Contains(IrInvariants.Verify(broken, Compilation), static v => v.StartsWith("I32"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Verify_BreakOutsideItsLoop_ReportsI32()
    {
        var method = Build("BreakInWhile");
        var @while = Assert.Single(All<IrWhile>(method));
        var jump = Assert.Single(All<IrJump>(method));

        var broken = new IrMethod(method.Symbol, method.Parameters, method.This,
            new IrBlock([.. method.Body.Statements, jump], method.Body.Locals, method.Body.Source), method.Source);

        Assert.Same(@while.ExitLabel, jump.Target);
        Assert.Contains(IrInvariants.Verify(broken, Compilation), static v => v.StartsWith("I32"));
    }
}
