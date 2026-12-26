#nullable enable
using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Compiler.Ir.Building;
using Kassyi.Curius.Compiler.Ir.Classifying;
using Kassyi.Curius.Compiler.Ir.Decisions;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Splitting;
using Kassyi.Curius.Compiler.Ir.Statements;
using Kassyi.Curius.Compiler.Lowering;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

[Category(TestCategory.Compiler)]
public class IrLoopTests
{
    private static Compilation Compilation => IrTestCases.Compile(IrTestCases.LoopCases);

    private static T Single<T>(IrMethod method) where T : IrNode =>
        Assert.Single(IrNodeChildren.DescendantsAndSelf(method.Body).OfType<T>());

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Build_DoWhile_BuildsIrDoWhile()
    {
        var method = IrTestCases.Build(IrTestCases.WhileCases, "IrWhileCases.Loops", "DoWhile");
        var doWhile = Assert.IsType<IrDoWhile>(Assert.Single(method.Body.Statements));

        var children = IrNodeChildren.Of(doWhile);
        Assert.Equal(2, children.Length);
        Assert.Same(doWhile.Body, children[0]);
        Assert.Same(doWhile.Condition, children[1]);
        Assert.Equal(IrLoopRole.EachIterationAfterBody, IrNodeChildren.LoopRoleOf(doWhile, doWhile.Condition));
        Assert.StartsWith("do\n{\n", IrTestCases.PrintLf(doWhile));
        Assert.Empty(IrInvariants.Verify(method, IrTestCases.Compile(IrTestCases.WhileCases)));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("For", 1, true, 1)]
    [InlineData("ForTwoDeclarators", 2, true, 2)]
    [InlineData("ForExpressions", 2, true, 2)]
    [InlineData("ForEver", 0, false, 0)]
    public void Build_For_KeepsSpellingChildOrder(string name, int before, bool hasCondition, int incrementors)
    {
        var @for = Single<IrFor>(IrTestCases.BuildLoop(name));

        Assert.Equal(before, @for.Before.Length);
        Assert.Equal(hasCondition, @for.Condition is not null);
        Assert.Equal(incrementors, @for.Incrementors.Length);

        IrNode[] expected =
        [
            .. @for.Before, .. @for.Condition is { } condition ? [condition] : Array.Empty<IrNode>(),
            .. @for.Incrementors, @for.Body
        ];
        Assert.Equal(expected, IrNodeChildren.Of(@for));
        IrLoopRole[] roles =
        [
            .. @for.Before.Select(static _ => IrLoopRole.Once),
            .. @for.Condition is null ? [] : new[] { IrLoopRole.EachIterationBeforeBody },
            .. @for.Incrementors.Select(static _ => IrLoopRole.EachIterationAfterBody),
            IrLoopRole.Body
        ];
        Assert.Equal(roles, IrNodeChildren.Of(@for).Select(child => IrNodeChildren.LoopRoleOf(@for, child)));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void LoopRoleOf_NodeOutsideTheLoop_Throws()
    {
        var @for = Single<IrFor>(IrTestCases.BuildLoop("For"));
        var other = Single<IrFor>(IrTestCases.BuildLoop("ForTwoDeclarators"));

        var exception = Assert.Throws<InvalidOperationException>(() => IrNodeChildren.LoopRoleOf(@for, other.Body));
        Assert.Contains("IrBlock", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Build_ForConditionLocal_IsAConditionLocal()
    {
        var method = IrTestCases.BuildLoop("ForConditionLocal");
        var @for = Single<IrFor>(method);

        Assert.Equal(["i"], @for.Locals.Select(static local => local.Name));
        Assert.Equal(["next"], @for.ConditionLocals.Select(static local => local.Name));
        Assert.Empty(IrInvariants.Verify(method, Compilation));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("ForOutVarIncrementor")]
    [InlineData("ForPatternIncrementor")]
    public void Build_For_LocalsOutsideTheTwoSets_StayOpaque(string name)
    {
        var method = IrTestCases.BuildLoop(name);
        var opaque = Single<IrOpaqueStatement>(method);

        Assert.Equal(IrOpaqueReason.UnsupportedShape, opaque.Reason);
        Assert.IsType<ForStatementSyntax>(opaque.Syntax);
        Assert.DoesNotContain(IrNodeChildren.DescendantsAndSelf(method.Body), static node => node is IrFor);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Build_For_IncrementorBlockUnwrapped()
    {
        var @for = Single<IrFor>(IrTestCases.BuildLoop("ForTwoDeclarators"));

        Assert.Equal(2, @for.Incrementors.Length);
        Assert.All(@for.Incrementors, static incrementor => Assert.IsType<IrIncrement>(incrementor));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ForEachArray", "Array", "data")]
    [InlineData("ForEachSpan", "Span", "span")]
    [InlineData("ForEachReadOnlySpan", "ReadOnlySpan", "span")]
    [InlineData("ForEachInlineArray", "InlineArray", "buffer")]
    public void Build_ForEach_ArraySpanInline(string name, string kind, string collection)
    {
        var method = IrTestCases.BuildLoop(name);
        var forEach = Single<IrForEach>(method);

        Assert.Equal(kind, forEach.CollectionKind.ToString());
        Assert.Equal(IrForEachElement.Value, forEach.Element);
        var reference = Assert.IsType<IrVariableReference>(forEach.Collection);
        Assert.Equal(collection, reference.Variable.Name);
        Assert.DoesNotContain(forEach.Variable, method.Body.Locals);
        Assert.Null(forEach.Decision);
        Assert.Empty(IrInvariants.Verify(method, Compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Build_ForEach_RefElementAndFieldInlineArray()
    {
        var refLoop = Single<IrForEach>(IrTestCases.BuildLoop("ForEachRefElement"));
        Assert.Equal(IrForEachElement.Ref, refLoop.Element);
        Assert.Equal(IrForEachCollection.Span, refLoop.CollectionKind);

        var method = IrTestCases.BuildLoop("ForEachInlineArrayField");
        var fieldLoop = Single<IrForEach>(method);
        Assert.Equal(IrForEachCollection.InlineArray, fieldLoop.CollectionKind);
        Assert.IsType<IrFieldReference>(fieldLoop.Collection);
        Assert.Empty(IrInvariants.Verify(method, Compilation));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("ForEachString")]
    [InlineData("ForEachSegment")]
    [InlineData("ForEachStructEnumerator")]
    [InlineData("ForEachDeconstruction")]
    [InlineData("ForEachNarrowing")]
    [InlineData("ForEachUserConversion")]
    [InlineData("ForEachRvalueInlineArray")]
    [InlineData("ForEachCollectionDeclaresLocal")]
    public void Build_ForEach_ClosedCollectionList(string name)
    {
        var method = IrTestCases.BuildLoop(name);
        var opaque = Single<IrOpaqueStatement>(method);

        Assert.Equal(IrOpaqueReason.UnsupportedShape, opaque.Reason);
        Assert.IsAssignableFrom<CommonForEachStatementSyntax>(opaque.Syntax);
        Assert.DoesNotContain(IrNodeChildren.DescendantsAndSelf(method.Body), static node => node is IrForEach);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ForEachInts", 1)]
    [InlineData("ForEachStrings", 1)]
    [InlineData("ForEachJagged", 2)]
    public void Build_ForEach_ArrayElementIdentity(string name, int loops)
    {
        var method = IrTestCases.BuildLoop(name);
        var forEachLoops = IrNodeChildren.DescendantsAndSelf(method.Body).OfType<IrForEach>().ToList();

        Assert.Equal(loops, forEachLoops.Count);
        Assert.All(forEachLoops, static loop =>
        {
            Assert.Equal(IrForEachCollection.Array, loop.CollectionKind);
            Assert.Equal(IrForEachElement.Value, loop.Element);
        });
        Assert.Empty(IrInvariants.Verify(method, Compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ForEach_UpdateWithNewCollection_DropsDecision()
    {
        var forEach = Single<IrForEach>(IrTestCases.BuildLoop("ForEachArray"));
        var site = new IrErrorSite(forEach.Collection.Source, "NullReference", "collection is null");
        var decided = forEach.WithDecision(new IrForEachDecision(site));
        var newBody = new IrBlock([], [], forEach.Body.Source);

        var sameCollection = decided.Update(decided.Collection, newBody);
        Assert.Same(decided.Decision, sameCollection.Decision);

        var reference = Assert.IsType<IrVariableReference>(decided.Collection);
        var newCollection = new IrVariableReference(reference.Variable, reference.IsDeclaration, reference.Category,
            reference.ConstantValue, reference.Source);
        var otherCollection = decided.Update(newCollection, decided.Body);
        Assert.Null(otherCollection.Decision);
        Assert.Same(decided.ContinueLabel, otherCollection.ContinueLabel);
        Assert.Same(decided.ExitLabel, otherCollection.ExitLabel);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void VerifyForEachLoops_UndecidedOrSpanCheck_ReportsI36()
    {
        var array = Single<IrForEach>(IrTestCases.BuildLoop("ForEachArray"));
        var span = Single<IrForEach>(IrTestCases.BuildLoop("ForEachSpan"));
        var site = new IrErrorSite(span.Collection.Source, "NullReference", "collection is null");

        Assert.Contains(IrDecisionInvariants.VerifyForEachLoops(array), static v => v.StartsWith("I36"));
        Assert.Empty(IrDecisionInvariants.VerifyForEachLoops(array.WithDecision(new IrForEachDecision(null))));
        Assert.Contains(IrDecisionInvariants.VerifyForEachLoops(span.WithDecision(new IrForEachDecision(site))),
            static v => v.StartsWith("I36"));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ForSplitInIncrementor")]
    [InlineData("DoSplitInCondition")]
    public void Planner_NewLoops_OnePlanPerLoop(string name)
    {
        var classified = IrClassifier.Classify(IrTestCases.BuildLoop(name), Compilation);
        var plans = IrSpillPlanner.Plan(classified, Compilation);

        var loop = Single<IrLoop>(classified);
        var loopPlan = Assert.Single(plans.Statements, plan => plan.Statement == loop);
        Assert.Equal(IrSpillFallback.None, loopPlan.Fallback);
        Assert.Empty(loopPlan.Steps);
        Assert.Equal(IrSpillApplySkip.LoopCondition, IrSpillApplySkips.Of(loopPlan));
        Assert.Equal(2, plans.Statements.Length);
    }

    // mutant: IrSpillPlanner.cs HeaderOf without the parts of @for.Before
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ForShuffleInInitializer")]
    [InlineData("ForShuffleAfterBareDeclarator")]
    [InlineData("ForShuffleInCondition")]
    [InlineData("DoShuffleInCondition")]
    [InlineData("ForEachShuffleInCollection")]
    public void Plan_LoopHeaders_KeyedByLoopAndSkipped(string name)
    {
        var classified = IrClassifier.Classify(IrTestCases.BuildLoop(name), Compilation);
        var plans = IrSpillPlanner.Plan(classified, Compilation);

        var plan = Assert.Single(plans.Statements);
        Assert.Same(Single<IrLoop>(classified), plan.Statement);
        Assert.Equal(IrSpillApplySkip.LoopCondition, IrSpillApplySkips.Of(plan));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Scan_BarrierInForBefore_IsOtherSplit()
    {
        var classified = IrClassifier.Classify(IrTestCases.BuildLoop("ForBarrierInBefore"), Compilation);
        var scan = IrBodyScan.Scan(classified, Compilation);

        Assert.Equal(0, scan.InPlaceBarriers);
        Assert.Equal((IrBodyIneligibility.SplitCall, "BlockBarrier"), scan.Reason(IrSplitPolicy.BlockBarrierInPlace));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(IrTestCases.LoopCases, IrTestCases.LoopsType, "For")]
    [InlineData(IrTestCases.WhileCases, "IrWhileCases.Loops", "DoWhile")]
    [InlineData(IrTestCases.LoopCases, IrTestCases.LoopsType, "ForEachArray")]
    [InlineData(IrTestCases.JumpCases, IrTestCases.JumpsType, "LabeledStatement")]
    [InlineData(IrTestCases.JumpCases, IrTestCases.JumpsType, "LabelWithoutGoto")]
    [InlineData(IrTestCases.JumpCases, IrTestCases.JumpsType, "BreakInWhile")]
    public void SplitLowering_NewLoop_FailsUnsupportedStatement(string testCase, string type, string name)
    {
        var compilation = IrTestCases.Compile(testCase);
        var classified = IrClassifier.Classify(IrTestCases.Build(testCase, type, name), compilation);

        var lowered = IrSplitLowering.Apply(classified, compilation, out var failure);

        Assert.Null(lowered);
        Assert.Equal(IrSplitLoweringFailureKind.UnsupportedStatement, failure.Kind);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ForSplitInIncrementor")]
    [InlineData("DoSplitInCondition")]
    public void Bridge_HeaderSplit_KeepsSyntaxRoute(string name)
    {
        var compilation = Compilation;
        var symbol = IrTestCases.FindMethod(compilation, IrTestCases.LoopsType, name);
        var declaration = (MethodDeclarationSyntax)symbol.DeclaringSyntaxReferences[0].GetSyntax();
        var body = declaration.Body ?? throw new InvalidOperationException("The case has a block body.");
        var model = compilation.GetSemanticModel(declaration.SyntaxTree);

        AstLoweringPipeline.HoistSplitPointsWithIr(body, !symbol.ReturnsVoid, model, symbol, out var outcomes);

        var loopSyntax = declaration.DescendantNodes()
            .Single(static node => node is ForStatementSyntax or DoStatementSyntax);
        var outcome = Assert.Single(outcomes, o => o.Source == loopSyntax.Span);
        Assert.False(outcome.IsLowered);
        Assert.Empty(outcome.Printed);
        Assert.Equal(IrSpillApplySkip.LoopCondition, outcome.Skip);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(IrTestCases.LoopCases, IrTestCases.LoopsType)]
    [InlineData(IrTestCases.JumpCases, IrTestCases.JumpsType)]
    public void EveryCase_KeepsTheInvariants(string testCase, string type)
    {
        var compilation = IrTestCases.Compile(testCase);
        var built = 0;
        foreach (var method in IrTestCases.BuildAll(testCase, type))
        {
            built++;
            Assert.Equal([], IrInvariants.Verify(method, compilation).Select(v => method.Symbol.Name + ": " + v));
            IrCoverage.AssertSpansAreNodes(method, compilation);
        }

        Assert.True(built > 10, $"Only {built} methods were built.");
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(IrTestCases.LoopCases, IrTestCases.LoopsType)]
    [InlineData(IrTestCases.JumpCases, IrTestCases.JumpsType)]
    public void Labels_SymbolNeverNull_NamesNeverSpelledForLoops(string testCase, string type)
    {
        var labels = 0;
        foreach (var method in IrTestCases.BuildAll(testCase, type))
        {
            foreach (var node in IrNodeChildren.DescendantsAndSelf(method.Body))
            {
                IrLabel[] reached = node switch
                {
                    IrLoop loop => [loop.ContinueLabel, loop.ExitLabel],
                    IrJump jump => [jump.Target],
                    IrLabeledStatement labeled => [labeled.Label],
                    _ => []
                };
                foreach (var label in reached)
                {
                    labels++;
                    Assert.NotNull(label.Symbol);
                    Assert.Equal(label.Symbol.Name, label.Name);
                }
            }
        }

        Assert.True(labels > 10, $"Only {labels} labels were reached.");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Verify_LoopWithAnIntCondition_ReportsI26()
    {
        var method = IrTestCases.Build(IrTestCases.WhileCases, "IrWhileCases.Loops", "DoWhile");
        var doWhile = Assert.IsType<IrDoWhile>(method.Body.Statements[0]);
        var dataParam = method.Parameters.Single(static p => p.Name == "data");
        var intCondition = new IrVariableReference(dataParam, false, IrCategory.Value, default,
            doWhile.Condition.Source);

        var broken = WithStatements(method, [doWhile.Update(doWhile.Body, intCondition)]);

        Assert.Contains(IrInvariants.Verify(broken, IrTestCases.Compile(IrTestCases.WhileCases)),
            static v => v.StartsWith("I26"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Verify_ForWithMixedBefore_ReportsI31()
    {
        var method = IrTestCases.BuildLoop("ForExpressions");
        var @for = Single<IrFor>(method);
        var declaration = Single<IrFor>(IrTestCases.BuildLoop("For")).Before[0];
        var mixed = @for.Update([@for.Before[0], declaration], @for.Condition, @for.Incrementors, @for.Body);

        var broken = WithStatements(method, method.Body.Statements.Replace(@for, mixed));

        Assert.Contains(IrInvariants.Verify(broken, Compilation), static v => v.StartsWith("I31"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Verify_TwoLoopsSharingLabels_ReportsI33()
    {
        var method = IrTestCases.BuildLoop("For");
        var @for = Single<IrFor>(method);

        var broken = WithStatements(method, [.. method.Body.Statements, @for]);

        Assert.Contains(IrInvariants.Verify(broken, Compilation), static v => v.StartsWith("I33"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Verify_ForEachVariableInLocals_ReportsI34()
    {
        var method = IrTestCases.BuildLoop("ForEachArray");
        var forEach = Single<IrForEach>(method);

        var broken = new IrMethod(method.Symbol, method.Parameters, method.This,
            new IrBlock(method.Body.Statements, [.. method.Body.Locals, forEach.Variable], method.Body.Source),
            method.Source);

        Assert.Contains(IrInvariants.Verify(broken, Compilation), static v => v.StartsWith("I34"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Verify_InlineArrayForEachOverAValue_ReportsI35()
    {
        var method = IrTestCases.BuildLoop("ForEachInlineArray");
        var forEach = Single<IrForEach>(method);
        var value = new IrDefaultValue(forEach.Collection.Type, IrCategory.Value, forEach.Collection.Source);

        var broken = WithStatements(method,
            method.Body.Statements.Replace(forEach, forEach.Update(value, forEach.Body)));

        Assert.Contains(IrInvariants.Verify(broken, Compilation), static v => v.StartsWith("I35"));
    }

    private static IrMethod WithStatements(IrMethod method, ImmutableArray<IrStatement> statements) =>
        new(method.Symbol, method.Parameters, method.This,
            new IrBlock(statements, method.Body.Locals, method.Body.Source), method.Source);
}
