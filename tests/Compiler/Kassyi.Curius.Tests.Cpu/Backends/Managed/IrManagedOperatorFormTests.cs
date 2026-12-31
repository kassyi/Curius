#nullable enable
using Kassyi.Curius.Compiler.Backends.Managed;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Backends.Managed;

/// <summary>
/// The table of the operator, conditional and conversion forms of the managed writer: one method per form
/// (<c>IrManagedOperatorCases.cs</c>, and the forms in a source of this class), in a project with and without overflow
/// checks, with the C# the IR writes or the keys that keep the method on the syntax route
/// (<c>IrManagedOperatorForms.expected.yml</c>).
/// </summary>
[Category(TestCategory.Compiler)]
public class IrManagedOperatorFormTests(ITestOutputHelper output)
{
    private const string Cases = "Ir/IrManagedOperatorCases.cs";
    private const string Type = "IrManagedCases.IrManagedOperatorCases";
    private const string OtherType = "IrManagedCases.IrManagedOtherCases";

    // Forms that a file of TestCases/ would bring into the corpus tests of the C++ backend. dynamic is no device type.
    // The C++ and the effects of the other two differ between the routes: the IR drops the block of unsafe, which C++
    // has no use for, and the syntax walk misses the operator that (short)m calls before it narrows. The managed writer
    // keeps these two on the syntax route
    private const string OtherSource = """
        using Kassyi.Curius.Core;

        namespace IrManagedCases;

        public struct Amount
        {
            public int V;

            public static explicit operator int(Amount m) => 0;
        }

        public static class IrManagedOtherCases
        {
            [GpuDeviceFunction]
            public static void DynamicCast(object x) { object y = (dynamic)x; dynamic z = x; }

            [GpuDeviceFunction]
            public static int UnsafeBlock(int x, int y) { unsafe { return x + y; } }

            [GpuDeviceFunction]
            public static short UserExplicitNarrow(Amount m) => (short)m;
        }
        """;

    private const string ExpectedFile = "IrManagedOperatorForms.expected.yml";

    private static readonly string[] s_header =
    [
        "# What the managed writer does with each operator, conditional and conversion form of",
        "# IrManagedOperatorCases.cs and of the source in IrManagedOperatorFormTests.",
        "# IrManagedOperatorFormTests builds the lines again on every run, compares each written body with the body of",
        "# the syntax route, and writes a received file on a difference (IrExpectedFiles.ReceivedPath).",
        "#",
        "#   checked: the project has CheckForOverflowUnderflow",
        "#   written: the statements the IR writes",
        "#   kept:    why the method stays on the syntax route"
    ];

    // mutants: IrManagedOperatorKinds LeftShift -> RightShift; IrManagedOperatorWriter swaps the operands of the helper
    // call; IrManagedSupportOperators without a UserDefined test; IrManagedDroppedSyntax without UnsafeStatementSyntax
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Compare_EveryForm_IsWrittenAsTheSyntaxRouteOrKept()
    {
        var operators = IrTestCases.Compile(Cases);
        var others = RoslynTestUtility.CreateCompilation(OtherSource);

        IEnumerable<string> lines =
        [
            .. Rows(operators, Type, false), .. Rows(operators, Type, true),
            .. Rows(others, OtherType, false), .. Rows(others, OtherType, true)
        ];

        IrExpectedFiles.AssertMatches(ExpectedFile,
            string.Join("\n", s_header) + "\n" + IrExpectedFiles.SortedLines(lines), output);
    }

    private static IEnumerable<string> Rows(Compilation source, string typeName, bool isChecked)
    {
        Compilation compilation = source.WithOptions(
            ((CSharpCompilationOptions)source.Options).WithOverflowChecks(isChecked));
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var type = compilation.GetTypeByMetadataName(typeName);
        Assert.NotNull(type);
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>()
                     .Where(static member => member.MethodKind == MethodKind.Ordinary))
        {
            var prefix = $"- {{form: \"{method.Name}\", checked: {(isChecked ? "true" : "false")}, ";
            var outcome = IrManagedBodyComparer.Compare(compilation, method);
            if (outcome.Kind == IrManagedBodyResultKind.Ineligible)
            {
                yield return $"{prefix}kept: \"{Keys(compilation, method, outcome)}\"}}";
                continue;
            }

            Assert.True(outcome.Kind is IrManagedBodyResultKind.Equal or IrManagedBodyResultKind.Listed,
                $"{method.Name} ({isChecked}): {outcome.Kind} {outcome.Unlisted}\n{outcome.IrSource}");
            yield return $"{prefix}written: \"{Body(outcome.IrSource)}\"}}";
        }
    }

    private static string Keys(Compilation compilation, IMethodSymbol method, IrManagedBodyOutcome outcome)
    {
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var result = IrManagedBodyLowering.TryLower(front, IrManagedInputs.Profile(), CancellationToken.None);
        return result.Unsupported.IsDefaultOrEmpty
            ? $"{outcome.Reason} {outcome.Detail}"
            : string.Join(" ", result.Unsupported);
    }

    // The statements of the text that the generator emits, cut out of that text
    private static string Body(string source)
    {
        var body = Assert.IsType<MethodDeclarationSyntax>(SyntaxFactory.ParseMemberDeclaration(source)).Body;
        Assert.NotNull(body);
        var written = string.Join(" ", body.Statements.Select(statement =>
            source.AsSpan(statement.SpanStart, statement.Span.Length).ToString()));
        // The line of the expected file holds them between double quotes on one line, without escapes
        Assert.True(written.AsSpan().IndexOfAny("\"\\\r\n") < 0, written);
        return written;
    }
}
