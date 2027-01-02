#nullable enable
using System.Collections.Concurrent;
using System.Globalization;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Instantiation;
using Kassyi.Curius.Compiler.Lowering;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Kassyi.Curius.Tests.Shared.Analysis;

// The finder of the forms that only the CPU state machine cannot keep (StateMachineOnlyFormFinder) against what the
// diagnostics report under the state machine configuration, the reference: over every GPU method of the corpus (the
// files of TestCases/ and the differential kernels), a form is found where, and only where, its diagnostic is
// reported. A form that the finder misses would not show as a missing diagnostic but as a kernel put on the stacks
// that cannot hold it, as the choice of a model per kernel reads the finder
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class StateMachineOnlyFormFinderTests(ITestOutputHelper output)
{
    // Read by both corpus tests: one run of the analyzers and the generator over the corpus costs minutes
    private static readonly Lazy<CorpusScan> s_scan = new(Scan);

    private static readonly StateMachineOnlySourceContext s_sourceContext =
        new(BuildsCpuPaths: true, IsCuda: false, NeedsManagedStateMachines: true);

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SyntaxKind.OperatorDeclaration)]
    [InlineData(SyntaxKind.ConversionOperatorDeclaration)]
    [InlineData(SyntaxKind.GetAccessorDeclaration)]
    [InlineData(SyntaxKind.PropertyDeclaration)]
    [InlineData(SyntaxKind.IndexerDeclaration)]
    [InlineData(SyntaxKind.DestructorDeclaration)]
    public void FindInSource_MemberThatIsNoMethod_FindsTheSplitInIt(SyntaxKind kind)
    {
        var (model, root) = MemberKindCases();
        var member = root.DescendantNodes().First(node =>
            node.IsKind(kind) && node is not PropertyDeclarationSyntax { ExpressionBody: null });

        var found = StateMachineOnlyFormFinder.FindInSource(member, model, s_sourceContext);

        Assert.Equal(StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue, Assert.Single(found).Form);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void FindInSource_NodeThatIsNoMember_Throws()
    {
        var (model, root) = MemberKindCases();
        var type = root.DescendantNodes().First(static node => node.IsKind(SyntaxKind.ClassDeclaration));

        Assert.Throws<InvalidOperationException>(
            () => StateMachineOnlyFormFinder.FindInSource(type, model, s_sourceContext));
    }

    private static (SemanticModel Model, SyntaxNode Root) MemberKindCases()
    {
        var compilation = RoslynTestUtility.CreateCompilation(File.ReadAllText(RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Analysis", "Cases",
            "StateMachineOnlyMemberKindCases.cs")));
        var tree = compilation.SyntaxTrees.Single(static t =>
            t.ToString().Contains("StateMachineOnlyMemberKindCases", StringComparison.Ordinal));
        return (compilation.GetSemanticModel(tree), tree.GetRoot());
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Forms_OfBothStages_AreTheRowsLiftedOnStacks()
    {
        var lifted = Enum.GetValues<StateMachineOnlyForm>()
            .Where(static form => StateMachineOnlyForms.Describe(form).LiftedOnStacks)
            .Order()
            .ToArray();
        var found = StateMachineOnlyFormFinder.SourceForms
            .Concat(StateMachineOnlyFormFinder.LoweringForms)
            .Distinct()
            .Order()
            .ToArray();

        Assert.Equal(9, lifted.Length);
        Assert.Equal(lifted, found);

        // The held ref struct is the one form that both stages find: the analyzer finds the variable, the lowering the
        // span that a state reads across states
        Assert.Equal([StateMachineOnlyForm.HeldRefStruct],
            StateMachineOnlyFormFinder.SourceForms.Intersect(StateMachineOnlyFormFinder.LoweringForms));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FindInSource_EveryGpuMethodOfTheCorpus_EqualsTheReportsOfTheAnalyzers()
    {
        var scan = s_scan.Value;
        output.WriteLine($"{scan.Files} test case files, {scan.Differential} differential files");
        foreach (var pair in scan.SourceWitnesses.OrderBy(static p => p.Key))
        {
            output.WriteLine($"source {pair.Key}: {pair.Value}");
        }

        Assert.True(scan.SourceMismatches.IsEmpty, Describe(scan.SourceMismatches));

        // Each form that the corpus can show is shown, so that a finder that drops one is not left unnoticed. The use
        // of a function that has only a stack form needs another assembly (CrossAssemblyDiagnosticsTests)
        foreach (var form in StateMachineOnlyFormFinder.SourceForms.Where(static form =>
                     form != StateMachineOnlyForm.StackOnlyImport))
        {
            Assert.True(scan.SourceWitnesses.GetValueOrDefault(form) > 0, $"No GPU method of the corpus has {form}.");
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FindAfterLowering_EveryLoweredMethodOfTheCorpus_EqualsTheReportsOfTheGenerator()
    {
        var scan = s_scan.Value;
        foreach (var pair in scan.LoweringWitnesses.OrderBy(static p => p.Key))
        {
            output.WriteLine($"lowering {pair.Key}: {pair.Value}");
        }

        Assert.True(scan.LoweringMismatches.IsEmpty, Describe(scan.LoweringMismatches));
        foreach (var form in StateMachineOnlyFormFinder.LoweringForms)
        {
            Assert.True(scan.LoweringWitnesses.GetValueOrDefault(form) > 0,
                $"No method of the corpus has {form} after the lowering.");
        }
    }

    private static string Describe(ConcurrentBag<string> mismatches) =>
        string.Join(Environment.NewLine, mismatches.OrderBy(static line => line, StringComparer.Ordinal).Take(60));

    private static CorpusScan Scan()
    {
        var scan = new CorpusScan();
        (scan.Files, scan.Differential) = IrCoverageInputs.ForEach((compilation, trees) =>
            ScanCompilation(compilation, trees, scan));
        return scan;
    }

    // The test case files compile on their own and run the generator; the shared compilation is too large for that, so
    // its differential kernels are checked at the source stage only
    private static void ScanCompilation(Compilation compilation, SyntaxTree[] trees, CorpusScan scan)
    {
        var isShared = ReferenceEquals(compilation, RoslynTestUtility.SharedCompilation);
        var analyzerReports = new List<Diagnostic>();
        var generatorReports = new List<Diagnostic>();
        if (isShared)
        {
            var options = new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty,
                new TestAnalyzerConfigOptionsProvider("Cpu"));
            var withAnalyzers = compilation.WithAnalyzers(KernelDiagnostics.Analyzers, options);
            foreach (var tree in trees)
            {
                analyzerReports.AddRange(withAnalyzers
                    .GetAnalyzerSemanticDiagnosticsAsync(compilation.GetSemanticModel(tree), null,
                        CancellationToken.None)
                    .GetAwaiter().GetResult());
            }
        }
        else
        {
            var run = KernelDiagnostics.RunCompilationAsync(compilation, "Cpu").GetAwaiter().GetResult();
            analyzerReports.AddRange(run.Analyzer);
            generatorReports.AddRange(run.Generator);
        }

        var paths = trees.Select(static tree => tree.FilePath).ToHashSet(StringComparer.Ordinal);
        var sourceFound = new HashSet<string>(StringComparer.Ordinal);
        var loweredFound = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration) is not { } symbol ||
                    !GpuExecutionSpace.IsGpuFunction(symbol) || !declaration.HasBody())
                {
                    continue;
                }

                foreach (var finding in StateMachineOnlyFormFinder.FindInSource(declaration, model, s_sourceContext))
                {
                    sourceFound.Add(Key(finding.Form, finding.Location));
                }

                if (!isShared)
                {
                    foreach (var finding in FindLowered(declaration, model, symbol, compilation))
                    {
                        loweredFound.Add(Key(finding.Form, finding.Location));
                    }
                }
            }
        }

        // The analyzers report the source forms. The generator reports a held ref struct of the source again as a
        // safety net (the same place, so the keys equal), and the held ref struct of a span that a state reads across
        // states, which only the lowering finds
        var sourceExpected = KeysOf(analyzerReports, paths, StateMachineOnlyFormFinder.SourceForms, isLowering: false);
        var generatorSpans = KeysOf(generatorReports, paths, [StateMachineOnlyForm.HeldRefStruct], isLowering: true);
        var loweredExpected = KeysOf([.. generatorReports, .. analyzerReports], paths,
            [StateMachineOnlyForm.HeldRefLocal, StateMachineOnlyForm.SplitPointInUnsplitStatement], isLowering: true);
        loweredExpected.UnionWith(generatorSpans.Except(sourceExpected));

        // A split point that is left unsplit has exactly one report: of the analyzer where the source tells it, and of
        // the generator otherwise
        var unsplitInSource = analyzerReports
            .Where(d => paths.Contains(d.Location.GetLineSpan().Path) && IsUnsplitPlacement(d))
            .Select(static d => Key(StateMachineOnlyForm.SplitPointInUnsplitStatement, d.Location))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var key in unsplitInSource.Intersect(loweredExpected))
        {
            scan.LoweringMismatches.Add($"{Path.GetFileName(trees[0].FilePath)} lowering: reported twice: {key}");
        }

        loweredExpected.UnionWith(unsplitInSource.Intersect(loweredFound));

        scan.Compare(trees[0].FilePath, "source", sourceExpected, sourceFound, scan.SourceMismatches,
            scan.SourceWitnesses);
        if (!isShared)
        {
            scan.Compare(trees[0].FilePath, "lowering", loweredExpected, loweredFound.Except(sourceFound).ToHashSet(),
                scan.LoweringMismatches, scan.LoweringWitnesses);
        }
    }

    // What the generator lowers: a launchable kernel, and a device function that is not left out
    private static IEnumerable<StateMachineOnlyFinding> FindLowered(MethodDeclarationSyntax declaration,
        SemanticModel model, IMethodSymbol symbol, Compilation compilation)
    {
        var isKernel = StackOnlyExecution.IsKernel(symbol);
        if (IrCoverageInputs.IsUnlowerableGenericDeclaration(symbol, compilation) ||
            IrCoverageInputs.IsRefusedDiagnosticsCase(declaration, model, symbol) ||
            (isKernel
                ? !KernelDeclaration.IsLaunchable(symbol, compilation, CancellationToken.None)
                : AsyncDefinitions.IsLeftOut(symbol, compilation) || GenericDefinitions.IsLeftOut(symbol, compilation)))
        {
            return [];
        }

        var plan = MethodEmissionPlan.Create(declaration, model, isKernel);
        return plan.Lowered is { } lowered
            ? StateMachineOnlyFormFinder.FindAfterLowering(lowered, plan.SemanticModel)
            : [];
    }

    private static HashSet<string> KeysOf(IReadOnlyCollection<Diagnostic> diagnostics, HashSet<string> paths,
        IReadOnlyCollection<StateMachineOnlyForm> forms, bool isLowering)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var diagnostic in diagnostics)
        {
            if (!paths.Contains(diagnostic.Location.GetLineSpan().Path) ||
                FormOf(diagnostic, isLowering) is not { } form || !forms.Contains(form))
            {
                continue;
            }

            keys.Add(Key(form, diagnostic.Location));
        }

        return keys;
    }

    // The form that a diagnostic reports, or null for a diagnostic of another kind. The held ref struct of the analyzer
    // and the one of the generator have one id
    private static StateMachineOnlyForm? FormOf(Diagnostic diagnostic, bool isLowering)
    {
        var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
        switch (diagnostic.Id)
        {
            case "CURI0039":
                return StateMachineOnlyForm.HeldRefStruct;
            case "CURI0041":
                return StateMachineOnlyForm.HeldStackPointer;
            case "CURI0127" when message.Contains("runs on the CPU state machine", StringComparison.Ordinal):
                return StateMachineOnlyForm.CapturedVariableOutlivesScope;
            case "CURI0089" when message.Contains("runs only on the stack models", StringComparison.Ordinal):
                return StateMachineOnlyForm.StackOnlyImport;
            case "CURI0062":
                foreach (var form in (StateMachineOnlyForm[])
                         [
                             StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue,
                             StateMachineOnlyForm.SuspendingCallAfterRefStructValue,
                             StateMachineOnlyForm.CallOfSuspendingStructMember,
                             StateMachineOnlyForm.SplitPointInUnsplitStatement
                         ])
                {
                    if (message.Contains(StateMachineOnlyForms.ContextOf(form), StringComparison.Ordinal))
                    {
                        return form;
                    }
                }

                return null;
            case "CURI0003" when isLowering &&
                                 message.Contains(GpuCodeConstraints.RefLocalHeldByCpuStateMachine,
                                     StringComparison.Ordinal):
                return StateMachineOnlyForm.HeldRefLocal;
            default:
                return null;
        }
    }

    // Whether the analyzer reports a split point for the scope or the expression that it stands in
    private static bool IsUnsplitPlacement(Diagnostic diagnostic) =>
        diagnostic.Id is "CURI0043" or "CURI0062" ||
        (diagnostic.Id == "CURI0003" &&
         diagnostic.GetMessage(CultureInfo.InvariantCulture)
             .Contains(GpuCodeConstraints.BarrierInUsingScope, StringComparison.Ordinal));

    // The place as a diagnostic names it, by the file and the start
    private static string Key(StateMachineOnlyForm form, Location location)
    {
        var span = location.GetLineSpan();
        return $"{form} {Path.GetFileName(span.Path)}({span.StartLinePosition.Line + 1}," +
               $"{span.StartLinePosition.Character + 1})";
    }

    private sealed class CorpusScan
    {
        public int Files { get; set; }

        public int Differential { get; set; }

        public ConcurrentBag<string> SourceMismatches { get; } = [];

        public ConcurrentBag<string> LoweringMismatches { get; } = [];

        public ConcurrentDictionary<StateMachineOnlyForm, int> SourceWitnesses { get; } = new();

        public ConcurrentDictionary<StateMachineOnlyForm, int> LoweringWitnesses { get; } = new();

        public void Compare(string file, string stage, HashSet<string> expected, HashSet<string> found,
            ConcurrentBag<string> mismatches, ConcurrentDictionary<StateMachineOnlyForm, int> witnesses)
        {
            foreach (var key in expected.Except(found))
            {
                mismatches.Add($"{Path.GetFileName(file)} {stage}: reported, not found: {key}");
            }

            foreach (var key in found.Except(expected))
            {
                mismatches.Add($"{Path.GetFileName(file)} {stage}: found, not reported: {key}");
            }

            foreach (var key in expected.Intersect(found))
            {
                foreach (var form in Enum.GetValues<StateMachineOnlyForm>())
                {
                    if (key.StartsWith($"{form} ", StringComparison.Ordinal))
                    {
                        witnesses.AddOrUpdate(form, 1, static (_, count) => count + 1);
                    }
                }
            }
        }
    }
}
