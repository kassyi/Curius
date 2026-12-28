#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// CURI0039 / CURI0041 follow the control flow graph: a local is reported when it is live right after a point where the
/// CPU dialects split the state machine (a barrier, a warp shuffle, a grid sync, a gap of a Gpu.SyncGrid body, a call
/// that suspends), on any path including the back edge of a loop
/// (#668 (A ref struct local that crosses a Gpu.SyncGrid gap is not diagnosed)).
/// </summary>
[Category(TestCategory.Compiler)]
public class CrossBarrierFlowAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierLocals_LiveAfterSplit_ReportedOnlyWhenLiveAfterSplit()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierFlowKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ThenBy(static d => d.Id, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 31, 19, 31, 23),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 55, 14, 55, 21),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 83, 19, 83, 23),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 93, 19, 93, 20),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 106, 23, 106, 24),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 132, 14, 132, 21),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 143, 17, 143, 22),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 152, 14, 152, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 162, 14, 162, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 175, 14, 175, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 189, 14, 189, 15),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 234, 19, 234, 23),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 257, 14, 257, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 281, 14, 281, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 305, 14, 305, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 316, 14, 316, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 328, 14, 328, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 350, 14, 350, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 363, 14, 363, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 375, 14, 375, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 399, 14, 399, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 430, 14, 430, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 439, 14, 439, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 458, 14, 458, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 467, 14, 467, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 480, 14, 480, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 499, 14, 499, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 509, 14, 509, 15),
                (CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id, 519, 14, 519, 15)
            ],
            actual);
    }

    // The liveness follows the rule the lowering spills arguments by (SpilledArguments, #850): a span that an earlier
    // argument changes stays in place, so the call reads it again when it resumes
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierSpilledArgument_SpanChangedByEarlierArgument_ReportsChangedSpan()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierSpilledArgumentKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 27, 59, 27, 60),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 32, 63, 32, 64),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 41, 67, 41, 68)
            ],
            actual);
    }

    // A by-value ref struct parameter cannot be kept in the frame either: the CPU dialects pass the original argument
    // again when the state machine resumes, so a change made before a split point is lost (#965)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierRefStructParameters_ChangedBeforeAndLiveAfterSplit_ReportsDiagnostics()
    {
        // The case binds: an invalid body builds no control flow graph and would report nothing
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext("Analyzers/BarrierUsage/CrossBarrierRefStructParameterKernels.cu.cs");
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierRefStructParameterKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var actual = diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ThenBy(static d => d.Id, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 32, 38, 32, 39),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 41, 51, 41, 53),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 51, 52, 51, 54),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 72, 54, 72, 55),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 84, 41, 84, 42),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 93, 46, 93, 47),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 171, 55, 171, 56),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 179, 55, 179, 56),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 195, 54, 195, 55),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 205, 19, 205, 23),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 249, 53, 249, 59),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 318, 66, 318, 67),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 326, 66, 326, 67),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 335, 74, 335, 75),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 345, 19, 345, 23),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 358, 59, 358, 60),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 374, 55, 374, 61),
                (CuriusDiagnostics.CrossBarrierRefStructProhibited.Id, 399, 74, 399, 75),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 402, 9, 402, 38)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierRefStructParameters_PartKeptByTheFrame_IsNotReported()
    {
        const string TestCase = "Analyzers/BarrierUsage/CrossBarrierParameterPartKernels.cu.cs";

        // The case binds: an invalid body builds no control flow graph and would report nothing
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext(TestCase);
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        var diagnostics = await GeneratorTestRunner.TestAnalyzer(TestCase, s_analyzer).GetDiagnosticsAsync();

        Assert.DoesNotContain(diagnostics,
            static d => d.Id == CuriusDiagnostics.CrossBarrierRefStructProhibited.Id);

        // Each function of ChangedParameterPartKernels is a form that changes a part of its parameter c, which a frame
        // that keeps no part would lose (UnchangedParameterPartKernels also changes parts after the last split point,
        // which the walk does not tell apart, but its Read functions only read, except ReadBefore, which changes c and
        // reads only a copy after the barrier)
        var tree = compilation.SyntaxTrees
            .Single(static t => t.ToString().Contains("class ChangedParameterPartKernels", StringComparison.Ordinal));
        var model = compilation.GetSemanticModel(tree);
        var root = await tree.GetRootAsync();
        string[] Changes(string className) => root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == className)
            .Members
            .OfType<MethodDeclarationSyntax>()
            .Select(m => model.GetDeclaredSymbol(m) ?? throw new InvalidOperationException(m.Identifier.Text))
            .Where(m => ReferencePartChanges.MayChange(m.Parameters[0], m,
                ImmutableArray<ImmutableArray<Kassyi.Curius.Compiler.Layout.StructAbiMember>>.Empty, compilation))
            .Select(static m => m.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var changing = root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(static c => c.Identifier.Text == "ChangedParameterPartKernels")
            .Members
            .OfType<MethodDeclarationSyntax>()
            .Select(static m => m.Identifier.Text)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(changing);
        Assert.Equal(changing, Changes("ChangedParameterPartKernels"));
        Assert.DoesNotContain(Changes("UnchangedParameterPartKernels"),
            static name => name.StartsWith("Read", StringComparison.Ordinal) && name != "ReadBefore");
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task ChangedRefStructParameters_OnlyThoseTheFrameCannotKeep_AreReported()
    {
        // mutant: ReferencePartChanges that finds no change, or KeptParameters that takes a kernel or keeps a ref field
        // mutant: ReferencePartChanges.Writes without ReturnsByRef -> the functions named "Through..." are lost
        // mutant: ReferencePartChanges.Writes always true where the function returns by reference ->
        // ValueBesideAFunctionThatReadsAnElement is reported
        const string TestCase = "Analyzers/BarrierUsage/KeptRefStructParameterKernels.cu.cs";
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext(TestCase);
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        var diagnostics = await GeneratorTestRunner.TestAnalyzer(TestCase, s_analyzer).GetDiagnosticsAsync();

        var root = await compilation.SyntaxTrees
            .Single(static t => t.ToString().Contains("class LostParameterKernels", StringComparison.Ordinal))
            .GetRootAsync();
        var expected = root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(static c => c.Identifier.Text == "LostParameterKernels")
            .Members
            .OfType<MethodDeclarationSyntax>()
            .Select(static m => $"{CuriusDiagnostics.CrossBarrierRefStructProhibited.Id} {m.Identifier.Text}(c)")
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(expected);

        var actual = diagnostics
            .Select(d =>
            {
                var node = root.FindNode(d.Location.SourceSpan);
                var method = node.FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.Text;
                return $"{d.Id} {method}({root.GetText().ToString(d.Location.SourceSpan)})";
            })
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(expected, actual);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task ParameterPassedOnToACalleeThatCannotKeepIt_IsReportedAtTheCaller()
    {
        // mutant: UnkeptArguments.Exist always false -> the Lost functions of HiddenPartCursor are lost
        // mutant: UnkeptArguments without the way through a reference -> LostBehindAReference is lost
        // mutant: UnkeptArguments without the parts of ReferenceEscapes -> the functions that store an address are lost
        // mutant: ReferencePartChanges.MayChange always false -> LostToALaterWrite and LostToALaterWriteOfAnAlias are lost
        // mutant: KeptParameters.GetKeptByCaller that keeps nothing -> the Kept functions of HiddenPartCursor are reported
        // mutant: ReferenceWrites.IsReferenceTo without the captured parameter -> LostCapturedArray is lost
        const string TestCase = "Analyzers/BarrierUsage/UnkeptArgumentKernels.cu.cs";
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext(TestCase);
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

        var diagnostics = await GeneratorTestRunner.TestAnalyzer(TestCase, s_analyzer).GetDiagnosticsAsync();

        var root = await compilation.SyntaxTrees
            .Single(static t => t.ToString().Contains("class UnkeptArgumentFunctions", StringComparison.Ordinal))
            .GetRootAsync();
        Assert.Equal(
            [
                "LostBehindAReference(c)", "LostBesideAReference(c)", "LostCapturedArray(c)", "LostInACallee(c)",
                "LostThroughARefField(c)", "LostToALaterConstructor(c)", "LostToALaterWrite(c)", "LostToALaterWriteOfAnAlias(c)",
                "LostToASavedAddress(c)", "LostToAnEarlierNumber(c)", "LostToAnEarlierPointer(c)"
            ],
            diagnostics
                .Where(static d => d.Id == CuriusDiagnostics.CrossBarrierRefStructProhibited.Id)
                .Select(d =>
                {
                    var method = root.FindNode(d.Location.SourceSpan).FirstAncestorOrSelf<MethodDeclarationSyntax>();
                    return $"{method?.Identifier.Text}({root.GetText().ToString(d.Location.SourceSpan)})";
                })
                .Order(StringComparer.Ordinal));
    }
}
