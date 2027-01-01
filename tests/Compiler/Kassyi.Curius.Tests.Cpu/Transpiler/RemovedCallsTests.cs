using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Lowering;
using Kassyi.Curius.Compiler.Semantics;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// Whether C# removes a call (<c>RemovedCalls</c>): partial methods without an implementation and
/// <c>[Conditional]</c> methods against the parse options and the <c>#define</c> / <c>#undef</c> of the file; and that
/// lowering leaves nothing of a removed call behind (<c>RemovedCallEraser</c>).
/// </summary>
[Category(TestCategory.Unit)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class RemovedCallsTests
{
    private static readonly Lazy<(Compilation Compilation, SyntaxTree Tree)> s_case = new(CreateCase);

    private static (Compilation Compilation, SyntaxTree Tree) CreateCase()
    {
        var compilation = RoslynTestUtility.CreateCompilationAt(
            "RemovedCallCases.cs",
            RoslynTestUtility.ReadTestCase("Transpiler/RemovedCallCases.cs"),
            ["OPTION_ON", "UNDEFINED_HERE"]
        );
        return (compilation, compilation.SyntaxTrees.Single());
    }

    private static MethodDeclarationSyntax FindMethod(string name) =>
        s_case.Value.Tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .First(m => m.Identifier.ValueText == name && (m.Body != null || m.ExpressionBody != null));

    private static SemanticModel Model => s_case.Value.Compilation.GetSemanticModel(s_case.Value.Tree);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Case_Compiles_WithoutErrors()
    {
        var errors = s_case.Value.Compilation.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => d.ToString())
            .ToList();

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("CallsNever", true)]
    [InlineData("CallsOptionOn", false)]
    [InlineData("CallsUndefinedHere", true)]
    [InlineData("CallsFileOn", false)]
    [InlineData("CallsInactiveDefine", true)]
    [InlineData("CallsEither", false)]
    [InlineData("CallsNoImplementation", true)]
    [InlineData("CallsWithImplementation", false)]
    [InlineData("CallsPlain", false)]
    [InlineData("CallsDebugAssert", true)]
    public void IsRemoved_CallOfCase_FollowsCSharp(string caller, bool expected)
    {
        var call = FindMethod(caller).DescendantNodes().OfType<InvocationExpressionSyntax>().Single();

        Assert.Equal(expected, RemovedCalls.IsRemoved(call, Model));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("CallsNeverThroughAccess", true)]
    [InlineData("CallsOptionOnThroughAccess", false)]
    [InlineData("CallsNeverThroughNestedAccess", true)]
    [InlineData("CallsOptionOnThroughNestedAccess", false)]
    [InlineData("CallsNever", true)]
    [InlineData("CallsPlain", false)]
    public void IsRemovedCall_BodyOfCase_AgreesOnSyntaxAndOperation(string caller, bool expected)
    {
        var body = FindMethod(caller).ExpressionBody?.Expression ?? throw new InvalidOperationException(caller);
        var operation = Model.GetOperation(body) ?? throw new InvalidOperationException(caller);
        var innermost = body.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Single();

        Assert.Equal(expected, RemovedCalls.IsRemovedCall(body, Model));
        Assert.Equal(expected, RemovedCalls.IsRemovedCall(operation));
        Assert.Equal(expected, RemovedCalls.IsInRemovedCall(innermost, Model));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsSuspendingFunction_BarrierOrShuffleOnlyInRemovedArgument_DoesNotSuspend()
    {
        Assert.True(Suspends("BumpAfterBarrier"));
        Assert.False(Suspends("CallsOnlyRemovedBarrier"));
        Assert.False(Suspends("ShufflesOnlyInRemovedCall"));
        Assert.False(Suspends("CallsOnlyRemovedBarrierThroughAccess"));
        Assert.True(Suspends("CallsKeptBarrierThroughAccess"));

        static bool Suspends(string name) =>
            SuspensionAnalysis.IsSuspendingFunction(
                Model.GetDeclaredSymbol<IMethodSymbol>(FindMethod(name)) ?? throw new InvalidOperationException(name),
                s_case.Value.Compilation
            );
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Lower_RemovedCallsWithSplitArguments_LeaveNoSplitShuffleOrArgument()
    {
        var method = FindMethod("SplitArgumentsKernel");
        var model = Model;

        var lowered = AstLoweringPipeline.Lower(method, model, model.GetDeclaredSymbol<IMethodSymbol>(method), false);

        Assert.Empty(lowered.CallSites);
        Assert.Equal(0, lowered.WarpSiteCount);
        Assert.DoesNotContain(
            Identifiers(lowered.LoweredBody),
            static name => name.Contains("BumpAfterBarrier", StringComparison.Ordinal) ||
                           name.Contains("Shuffle", StringComparison.Ordinal) ||
                           name.Contains("Trace", StringComparison.Ordinal) ||
                           name.StartsWith("__curius_seq", StringComparison.Ordinal) ||
                           name.StartsWith("__curius_spill", StringComparison.Ordinal)
        );
        var loop = Assert.Single(lowered.LoweredBody.DescendantNodes().OfType<ForStatementSyntax>());
        SyntaxAssert.Equivalent(["k++"], loop.Incrementors);
        SyntaxAssert.Equivalent(
            "Local(i)",
            Assert.Single(
                lowered.LoweredBody.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                static call => call.Expression is IdentifierNameSyntax { Identifier.ValueText: "Local" }
            )
        );
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Erase_RemovedCalls_KeepTheOriginalSpans()
    {
        var method = FindMethod("SplitArgumentsKernel");
        var model = Model;

        var lowered = AstLoweringPipeline.Lower(method, model, model.GetDeclaredSymbol<IMethodSymbol>(method), false);

        // The two removed statements and the empty body of Local map back to the calls they replace
        var replacements = lowered.LoweredBody.DescendantNodes()
            .Where(static n => n is EmptyStatementSyntax ||
                               n is BlockSyntax { Statements.Count: 0, Parent: LocalFunctionStatementSyntax })
            .ToList();
        Assert.Equal(3, replacements.Count);
        Assert.All(
            replacements,
            replacement =>
            {
                var location = model.GetOriginalLocation(replacement);
                Assert.NotNull(location);
                Assert.Contains("Trace(", s_case.Value.Tree.GetText().ToString(location.SourceSpan),
                    StringComparison.Ordinal);
            }
        );
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Erase_BodyOfTheCompilation_RemovesEachForm()
    {
        var method = FindMethod("SplitArgumentsKernel");

        var erased = RemovedCallEraser.Erase(method.Body ?? throw new InvalidOperationException(), Model);

        Assert.DoesNotContain("Trace", Identifiers(erased));
        SyntaxAssert.Equivalent(
            [
                "int i = ThreadIndex.X;",
                "void Local(int value) { }",
                ";",
                ";",
                "for (int k = 0; k < 2; k++) { data[i] += 1; }",
                "Local(i);"
            ],
            erased.Statements
        );
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Erase_CallsDeclaringVariables_DeclareTheUsedOnes()
    {
        var method = FindMethod("DeclaresVariables");

        var erased = RemovedCallEraser.Erase(method.Body ?? throw new InvalidOperationException(), Model);

        SyntaxAssert.Equivalent(
            [
                ";",
                "int used;",
                "used = 2;",
                ";",
                "int conditional;",
                "conditional = 3;",
                ";",
                ";",
                ";",
                "int i;",
                "{ int loop; for (i = 0; i < 2; i++) { loop = i; data[i] = loop + used + conditional; } }",
                "switch (i) { case 0: ; int shared; break; default: shared = 4; data[i] = shared; break; }"
            ],
            erased.Statements
        );
    }

    private static IEnumerable<string> Identifiers(SyntaxNode node) =>
        node.DescendantTokens()
            .Where(static token => token.IsKind(SyntaxKind.IdentifierToken))
            .Select(static token => token.ValueText);
}
