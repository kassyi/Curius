#nullable enable
using Kassyi.Curius.Compiler.Opening;

namespace Kassyi.Curius.Tests.Cpu.Opening;

/// <summary>
/// The closed list of the deconstructing assignments that are opened (<see cref="DeconstructionScope"/>), a form per row.
/// A form that the list does not take keeps its text.
/// </summary>
[Category(TestCategory.Compiler)]
public class DeconstructionScopeTests
{
    private const string OtherForms = "OtherDeconstructions";

    private static readonly Lazy<Compilation> s_forms = new(static () =>
        OpenedCompilations.Create(RoslynTestUtility.ReadTestCase("Opening/DeconstructionForms.cu.cs")));

    [Theory]
    [InlineData("Locals")]
    [InlineData("Parameters")]
    [InlineData("Fields")]
    [InlineData("Elements")]
    [InlineData("NewVariables")]
    [InlineData("NewAndOldVariables")]
    [InlineData("Discards")]
    [InlineData("DiscardedConstants")]
    [InlineData("Conversions")]
    [InlineData("TupleOfACall")]
    [InlineData("TupleOfAVariable")]
    [InlineData("InsideABranch")]
    [Scenario(TestScenario.HappyPath)]
    public void Open_ListedForm_LeavesNoDeconstruction(string name)
    {
        var opened = OpenedCompilations.Open(s_forms.Value, name);

        Assert.Contains(OpenedCompilations.GetMethod(s_forms.Value, name).DescendantNodes(),
            DeconstructionScope.IsDeconstruction);
        Assert.DoesNotContain(opened.DescendantNodes(), DeconstructionScope.IsDeconstruction);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Open_OtherForms_KeepTheirText()
    {
        var others = OpenedCompilations.GetMethod(s_forms.Value, "HostMethod").Parent;
        Assert.NotNull(others);
        var forms = others.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(static method => method.DescendantNodes().Any(DeconstructionScope.IsDeconstruction))
            .ToArray();

        // A form that is added to the test case is checked without a row of its own
        Assert.Equal(32, forms.Length);
        Assert.Equal(OtherForms, ((ClassDeclarationSyntax)others).Identifier.ValueText);
        Assert.All(forms, static form =>
            Assert.True(form.IsEquivalentTo(OpenedCompilations.Open(s_forms.Value, form.Identifier.ValueText)),
                form.Identifier.ValueText));
    }

    // Code that is being written, and a directive: C# reads the text and the lines around it from the source
    [Theory]
    [InlineData("(x, y, z) = (p, 1);")]
    [InlineData("(x, y) = (p, 1, 2);")]
    [InlineData("(x, y, z) = MakePair(p);")]
    [InlineData("var (v, w, u) = (p, 1);")]
    [InlineData("(x, y) = (p,\n#line 100\n1);")]
    [InlineData("(x, y) = (p,\n#pragma warning disable CURI5001\n1);")]
    [InlineData("(x, y) = (p,\n#nullable disable\n1);")]
    [InlineData("(x, y) = (p,\n#region value\n1\n#endregion\n);")]
    [InlineData("(x, y) = (p,\n#if true\n1\n#else\n2\n#endif\n);")]
    [InlineData("(x, y) = (p\n#if true\n+ 1\n#endif\n+ 3, 5);")]
    [Scenario(TestScenario.Boundary)]
    public void Open_OtherCountOrDirective_KeepsItsText(string statement)
    {
        var compilation = OpenedCompilations.Create($$"""
            using Kassyi.Curius.Core;
            public static partial class Kernels
            {
                [GpuDeviceFunction]
                public static (int, int) MakePair(int p) => (p, p);

                [GpuDeviceFunction]
                public static void Run(int p)
                {
                    int x, y, z;
                    {{statement}}
                }
            }
            """);

        Assert.Same(compilation, OpenedSources.Of(compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Open_AllForms_CompileWithoutErrors()
    {
        var opened = OpenedSources.Of(s_forms.Value);

        Assert.Empty(GetErrors(s_forms.Value));
        Assert.Empty(GetErrors(opened));
    }

    private static string[] GetErrors(Compilation compilation) =>
        compilation.GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())
            .ToArray();
}
