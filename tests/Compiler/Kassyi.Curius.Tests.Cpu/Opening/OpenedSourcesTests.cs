#nullable enable
using Kassyi.Curius.Compiler.Extensions;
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

    // Locations, values with their conversions, stores (C# 12.23.3.1)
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
        Assert.True(SyntaxFactory.AreEquivalent(SyntaxFactory.ParseStatement($"{{ {expected} }}"), body),
            $"{name}: {body}");
    }

    // An element of a literal is converted before the next element is computed (C# 10.2.13); a tuple that a call returns is
    // there as a whole before its elements are converted
    [Theory]
    [InlineData("(x, y) = (F(1), F(2));", """
        int openedValue0 = F(1); long openedConverted1 = openedValue0;
        int openedValue2 = F(2); double openedConverted3 = openedValue2;
        x = openedConverted1; y = openedConverted3;
        """)]
    [InlineData("(x, y) = G();", """
        var openedValue0 = G();
        long openedConverted1 = openedValue0.Item1; double openedConverted2 = openedValue0.Item2;
        x = openedConverted1; y = openedConverted2;
        """)]
    [Scenario(TestScenario.HappyPath)]
    public void Open_ConvertedElements_AreConvertedInTheOrderOfTheStandard(string statement, string expected)
    {
        var compilation = OpenedCompilations.Create($$"""
            using Kassyi.Curius.Core;
            public static partial class Kernels
            {
                [GpuDeviceFunction]
                public static int F(int p) => p;

                [GpuDeviceFunction]
                public static (int, int) G() => (1, 2);

                [GpuDeviceFunction]
                public static void Converted(long x, double y)
                {
                    {{statement}}
                }
            }
            """);

        var body = OpenedCompilations.Open(compilation, "Converted").Body;

        Assert.NotNull(body);
        Assert.True(SyntaxFactory.AreEquivalent(SyntaxFactory.ParseStatement($"{{ {expected} }}"), body), $"{body}");
    }

    // The calls and the statement behind them stay on their lines, and the method behind them is found
    [Theory]
    [InlineData("(x,\ny) = (F(1), // the first value\nF(\n2));")]
    [InlineData("(x, y)\n=\n(1, F(1));")]
    [InlineData("(a[F(0)],\na[\nF(1)]) = (F(2),\nF(3));")]
    [InlineData("(a[1 +\n2], x) = (F(1), 1 +\n\n2);")]
    [InlineData("(a[1 +\n2], x) = (F(1), 2);")]
    [InlineData("(x, y) = (1 +\n2, F(1));")]
    [InlineData("(pair.\nItem1, x) = (F(1),\nF(2));")]
    [InlineData("(x, y) = (F(1),\n#if true\nF(2)\n#else\nF(3)\n#endif\n);")]
    [InlineData("(x, y) = (F(\n#if true\n1 +\n#endif\nF(2)), 1);")]
    [InlineData("(x, y) = (F(1), /* two\nlines */ F(2));")]
    [InlineData("(_, _) = (1,\n2);")]
    [InlineData("(x, y) = (@\"a\nb\" == \"q\" ? 1 : 2, F(1));")]
    [InlineData("(b, y) = (@\"a\nb\" == \"q\" ? 1 : 2, F(1));")]
    [InlineData("(a[@\"a\nb\" == \"q\" ? 1 : 2], x) = (F(1),\nF(2));")]
    [InlineData("(x, y) = (F(1), @\"a\nb\" ==\n@\"\n\" ? 1 : 2);")]
    [Scenario(TestScenario.Boundary)]
    public void Open_StatementOverSeveralLines_KeepsTheLines(string statement)
    {
        var compilation = OpenedCompilations.Create($$"""
            using Kassyi.Curius.Core;
            public static partial class Kernels
            {
                [GpuDeviceFunction]
                public static int F(int p) => p;

                [GpuDeviceFunction]
                public static int Run(int[] a, (int, int) pair)
                {
                    int x = 0, y = 0;
                    byte b = 0;
                    {{statement}}
                    return F(x + y + b + pair.Item1);
                }

                [GpuDeviceFunction]
                public static int Behind(int p) => F(p);
            }
            """);
        var opened = OpenedCompilations.Open(compilation, "Run");

        Assert.DoesNotContain(opened.DescendantNodes(), DeconstructionScope.IsDeconstruction);
        Assert.Equal(GetLinesOfCalls(OpenedCompilations.GetMethod(compilation, "Run")), GetLinesOfCalls(opened));
        Assert.DoesNotContain(OpenedSources.Of(compilation).GetDiagnostics(),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var behind = OpenedCompilations.GetMethod(compilation, "Behind");
        var openedBehind = OpenedCompilations.Open(compilation, "Behind");
        Assert.True(behind.IsEquivalentTo(openedBehind));
        Assert.Equal(behind.GetLocation(), OpenedOrigins.ToUser(openedBehind.GetLocation()));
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

    // An internal error keeps the number of the tree, and is reported in the compilation of the user
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetSyntaxTreeOrdinal_UserTreeInTheOpenedCompilation_IsTheOneOfItsCopy()
    {
        var compilation = OpenedCompilations.Create(ReadForms());
        var user = compilation.SyntaxTrees.Last();
        var opened = OpenedSources.Of(compilation);

        Assert.DoesNotContain(user, opened.SyntaxTrees);
        Assert.Equal(compilation.SyntaxTrees.Count() - 1, SemanticModelExtensions.GetSyntaxTreeOrdinal(opened, user));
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

    // The tokens of each call: the opened statements drop the directives
    private static string[] GetLinesOfCalls(MethodDeclarationSyntax method) =>
        method.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Select(static call =>
                $"{string.Concat(call.DescendantTokens())} at {call.GetLocation().GetLineSpan().StartLinePosition.Line}")
            .ToArray();
}
