#nullable enable
using Kassyi.Curius.Compiler.Opening;

namespace Kassyi.Curius.Tests.Cpu.Opening;

/// <summary>
/// The opened compilation (<see cref="OpenedSources"/>): only with the switch on, with the statements in the order of the
/// C# standard, and with every place mapped back to the source of the user.
/// </summary>
[Category(TestCategory.Compiler)]
public class OpenedSourcesTests
{
    private static string ReadForms() => RoslynTestUtility.ReadTestCase("Opening/DeconstructionForms.cu.cs");

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_SwitchOff_IsTheCompilationItself()
    {
        var compilation = RoslynTestUtility.CreateCompilationAt("Kernels.cu.cs", ReadForms());

        Assert.Same(compilation, OpenedSources.Of(compilation));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_OpenedCompilation_IsNotOpenedAgain()
    {
        var opened = OpenedSources.Of(OpenedCompilations.Create(ReadForms()));

        Assert.Same(opened, OpenedSources.Of(opened));
    }

    // Locations, values, conversions, stores (C# 12.23.3.1)
    [Theory]
    [InlineData("Elements", """
        var openedArray0 = a; var openedIndex1 = i; ref readonly int openedCheck2 = ref openedArray0[openedIndex1];
        var openedArray3 = a; ref readonly int openedCheck4 = ref openedArray3[0];
        int openedValue5 = i++; int openedValue6 = Suspend(i);
        openedArray0[openedIndex1] = openedValue5; openedArray3[0] = openedValue6;
        """)]
    [InlineData("Conversions", """
        byte x; double y;
        int openedValue0 = p;
        double openedConverted1 = openedValue0;
        x = 1; y = openedConverted1;
        """)]
    [InlineData("TupleOfACall", """
        long x;
        var openedValue0 = MakePair(p, p);
        long openedConverted1 = openedValue0.Item1;
        x = openedConverted1; int y = openedValue0.Item2;
        """)]
    [InlineData("Discards", "int openedValue0 = Suspend(p);")]
    [Scenario(TestScenario.HappyPath)]
    public void Open_ListedForm_WritesTheStepsInOrder(string name, string expected)
    {
        var body = OpenedCompilations.Open(OpenedCompilations.Create(ReadForms()), name).Body;

        Assert.NotNull(body);
        Assert.True(SyntaxFactory.AreEquivalent(SyntaxFactory.ParseStatement($"{{ {expected} }}"), body), $"{name}: {body}");
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Open_StatementOverSeveralLines_KeepsTheLineOfWhatFollows()
    {
        var compilation = OpenedCompilations.Create("""
            using Kassyi.Curius.Core;
            public static partial class Kernels
            {
                [GpuDeviceFunction]
                public static int Run(int p)
                {
                    int x, y;
                    (x,
                        y) = (p, // the first value
                        p + 1);
                    int after = x + y;
                    return after;
                }
            }
            """);

        Assert.Equal(GetLineOfAfter(OpenedCompilations.GetMethod(compilation, "Run")),
            GetLineOfAfter(OpenedCompilations.Open(compilation, "Run")));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ToUser_PartsOfOpenedStatements_AreThePartsTheUserWrote()
    {
        var compilation = OpenedCompilations.Create(ReadForms());
        var source = compilation.SyntaxTrees.Last().GetText();
        var opened = OpenedCompilations.Open(compilation, "Elements");
        var call = opened.DescendantNodes().OfType<InvocationExpressionSyntax>().Single();
        var check = opened.DescendantNodes().OfType<RefExpressionSyntax>().First().Expression;

        Assert.Equal("Suspend(i)", source.ToString(OpenedOrigins.ToUser(call.GetLocation()).SourceSpan));
        Assert.Equal("a[i]", source.ToString(OpenedOrigins.ToUser(check.GetLocation()).SourceSpan));

        // Behind the opened statements the place moves back by what they grew
        var next = OpenedCompilations.GetMethod(compilation, "TargetTypedNew").Identifier;
        var openedNext = OpenedCompilations.Open(compilation, "TargetTypedNew").Identifier;
        Assert.NotEqual(next.Span, openedNext.Span);
        Assert.Equal(next.GetLocation(), OpenedOrigins.ToUser(openedNext.GetLocation()));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Open_VariableOfTheUserStartsWithTheSameWord_TakesAnotherWord()
    {
        var compilation = OpenedCompilations.Create("""
            using Kassyi.Curius.Core;
            public static partial class Kernels
            {
                [GpuDeviceFunction]
                public static int Run(int openedValue0)
                {
                    var (x, y) = (openedValue0, openedValue0 + 1);
                    return x + y;
                }
            }
            """);

        var opened = OpenedCompilations.Open(compilation, "Run");

        Assert.Contains(opened.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
            static variable => variable.Identifier.ValueText == "opened1Value0");
        Assert.DoesNotContain(OpenedSources.Of(compilation).GetDiagnostics(),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static int GetLineOfAfter(MethodDeclarationSyntax method) =>
        method.DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .Single(static variable => variable.Identifier.ValueText == "after")
            .GetLocation()
            .GetLineSpan()
            .StartLinePosition.Line;
}
