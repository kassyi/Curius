#nullable enable
using System.Diagnostics;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Instantiation;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Backends.Managed;

/// <summary>
/// The body the IR managed writer writes against the body the syntax route writes for a managed version
/// (<see cref="IrManagedBodyComparer"/>), on every device function of the IR corpus that the managed route lowers,
/// whether or not it has a managed version (<c>IrManagedBodyComparison.expected.yml</c>).
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class IrManagedBodyComparisonTests(ITestOutputHelper output)
{
    private const string ExpectedFile = "IrManagedBodyComparison.expected.yml";
    private const int TopShapes = 15;

    private static readonly Lazy<CorpusScan> s_scan = new(ScanCorpus);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Compare_CorpusDeviceFunctions_DifferOnlyInTheListedKinds()
    {
        var scan = s_scan.Value;
        output.WriteLine($"Scan: {scan.Elapsed.TotalSeconds:F1} s, {scan.Results.Count} device functions");
        foreach (var group in scan.Results.GroupBy(static result => result.Outcome.Kind).OrderBy(static g => g.Key))
        {
            output.WriteLine($"  {group.Key}: {group.Count()}");
        }

        output.WriteLine("Top ineligible shapes:");
        foreach (var group in scan.Results
                     .Where(static result => result.Outcome.Kind == IrManagedBodyResultKind.Ineligible)
                     .GroupBy(static result => result.Outcome.Reason + " " + result.Outcome.Detail)
                     .OrderByDescending(static g => g.Count())
                     .ThenBy(static g => g.Key, StringComparer.Ordinal)
                     .Take(TopShapes))
        {
            output.WriteLine($"  {group.Count(),5} {group.Key}");
        }

        var unlisted = scan.Results
            .Where(static result => result.Outcome.Kind == IrManagedBodyResultKind.Unlisted)
            .Select(static result => $"{result.Method}: {result.Outcome.Unlisted}\n{result.Outcome.IrSource}")
            .ToArray();
        Assert.Empty(unlisted);

        var written = scan.Results
            .Where(static result => result.Outcome.Kind != IrManagedBodyResultKind.Ineligible)
            .ToArray();
        Assert.NotEmpty(written);
        IrExpectedFiles.AssertMatches(ExpectedFile, Render(written), output);
    }

    public static TheoryData<string, string, string, string> StatementCases => new()
    {
        { IrManagedInputs.StatementType, "IfElse", "Equal", "" },
        { IrManagedInputs.StatementType, "IfWithoutBraces", "Equal", "" },
        { IrManagedInputs.StatementType, "ElseIf", "Equal", "" },
        { IrManagedInputs.StatementType, "WhileReturns", "Equal", "" },
        { IrManagedInputs.StatementType, "WhileWithoutBraces", "Equal", "" },
        { IrManagedInputs.StatementType, "NestedBlocks", "Equal", "" },
        { IrManagedInputs.StatementType, "SameNameInSiblingBlocks", "Equal", "" },
        { IrManagedInputs.StatementType, "DeducedLocal", "Equal", "" },
        { IrManagedInputs.StatementType, "TwoDeclarators", "Listed", "Declarators:1" },
        { IrManagedInputs.StatementType, "UninitializedLocal", "Equal", "" },
        { IrManagedInputs.StatementType, "StructLocal", "Equal", "" },
        { IrManagedInputs.StatementType, "SystemInt32Local", "Listed", "TypeSpelling:1" },
        { IrManagedInputs.StatementType, "NullableLocal", "Listed", "TypeSpelling:1" },
        { IrManagedInputs.StatementType, "NativeIntegerLocal", "Listed", "TypeSpelling:1" },
        { IrManagedInputs.StatementType, "KeywordNames", "Equal", "" },
        { IrManagedInputs.StatementType, "CommentedBody", "Equal", "" },
        { IrManagedInputs.StatementType, "LongLiteral", "Equal", "" },
        { IrManagedInputs.StatementType, "CharLiteral", "Equal", "" },
        { IrManagedInputs.StatementType, "BoolLiteral", "Equal", "" },
        { IrManagedInputs.StatementType, "DoubleLiteral", "Equal", "" },
        { IrManagedInputs.StatementType, "FloatLiteral", "Equal", "" },
        { IrManagedInputs.StatementType, "VoidReturn", "Equal", "" },
        {
            IrManagedInputs.StatementType, "ExpressionBodiedLiteral", "Listed",
            "ExpressionBody:1"
        },
        { IrManagedInputs.StatementType, "ConditionalDirective", "Equal", "" },
        { IrManagedInputs.StatementType, "PragmaInBody", "KeptDirective", "" },
        { IrManagedInputs.StatementType, "PragmaBeforeSemicolon", "KeptDirective", "" },
        { IrManagedInputs.StatementType, "ConstLocal", "Ineligible", "" },
        { IrManagedInputs.StatementType, "ReadRef", "Ineligible", "" },
        { IrManagedInputs.StatementType, "RefReturn", "Ineligible", "" },
        { IrManagedInputs.StatementType, "NullForgiving", "Ineligible", "" },
        { IrManagedInputs.StatementType, "ScopedLocal", "Ineligible", "" },
        { IrManagedInputs.StatementType, "DefaultLocal", "Ineligible", "" },
        { IrManagedInputs.StatementType, "NullLocal", "Ineligible", "" },
        { IrManagedInputs.ThisType, "Self", "Ineligible", "" }
    };

    [Theory]
    [MemberData(nameof(StatementCases))]
    [Scenario(TestScenario.HappyPath)]
    public void Compare_StatementCases_HaveThePredictedOutcome(string type, string method,
        string kind, string listed)
    {
        var compilation = IrTestCases.Compile(IrManagedInputs.StatementCases);

        var outcome = IrManagedBodyComparer.Compare(compilation, IrTestCases.FindMethod(compilation, type, method));

        Assert.True(kind == outcome.Kind.ToString(),
            $"{method}: {outcome.Kind} ({outcome.Unlisted})\n{outcome.IrSource}");
        Assert.Equal(listed, string.Join(",", outcome.Listed));
    }

    // The oracle of the comparison is the rewriter the managed version is written with, set up as GenerateCopy sets it
    // up: on the population, its body is the body of the generated managed version
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Compare_ManagedVersionPopulation_LegacyBodyIsTheGeneratedBody()
    {
        var population = s_scan.Value.Population;

        Assert.NotEmpty(population);
        Assert.Empty(population.Where(static entry => !entry.Same).Select(static entry => entry.Method.ToString()));
    }

    private static string Render(IEnumerable<ScanResult> written)
    {
        var lines = written
            .GroupBy(static result => (result.Method.File, result.Method.Method, result.Outcome.Kind,
                Differences: string.Join(",", result.Outcome.Listed)))
            .Select(static group => $"- {{file: \"{group.Key.File}\", method: \"{group.Key.Method}\", " +
                                    $"outcome: \"{group.Key.Kind}\", differences: \"{group.Key.Differences}\", " +
                                    $"count: {group.Count()}}}");
        return string.Join("\n", s_header) + "\n" + IrExpectedFiles.SortedLines(lines);
    }

    private static readonly string[] s_header =
    [
        "# The device functions of the IR corpus that the managed route lowers (whether or not they have a managed",
        "# version), with the body the IR managed writer writes compared, as syntax trees, with the body the syntax",
        "# route writes for a managed version. IrManagedBodyComparisonTests builds the lines again on every run and",
        "# fails on any difference, and on any difference that fits no kind; a difference writes a received file",
        "# (IrExpectedFiles.ReceivedPath).",
        "#",
        "#   outcome: Equal (the trees are equal), Listed (equal after the listed normalizations, in differences),",
        "#            KeptDirective (the body holds a directive the copy keeps: not compared), LegacyFailed (the",
        "#            syntax route threw: not compared)",
        "#   ExpressionBody: the syntax route keeps `=> e;`, the IR writes `{ return e; }`",
        "#   Declarators:    the syntax route keeps `T a = x, b = a;`, the IR writes one declaration per local",
        "#   TypeSpelling:   the syntax route writes global::System.Int32 / Nullable<T> / nint as the user named the",
        "#                   type, the IR writes the keyword / T? / global::System.IntPtr; the same type",
        "#   count: how many methods of the file with that name have the line"
    ];

    private static CorpusScan ScanCorpus()
    {
        var watch = Stopwatch.StartNew();
        var results = new ConcurrentBag<ScanResult>();
        var population = new ConcurrentBag<PopulationEntry>();
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is not { } symbol ||
                        !GpuExecutionSpace.IsGpuFunction(symbol) || !declaration.HasBody() ||
                        GenericDefinitions.IsLeftOut(symbol, compilation) ||
                        symbol.HasAttribute(KnownAttributes.GpuKernel))
                    {
                        continue;
                    }

                    var plan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
                    if (plan.Kind != MethodEmissionKind.DeviceFunction)
                    {
                        continue;
                    }

                    var where = IrCoverageInputs.Locate(tree, symbol);
                    results.Add(new ScanResult(where, IrManagedBodyComparer.Compare(compilation, symbol)));

                    // A recursive function gets a stack check around its body (ManagedStackCheck), which the IR route
                    // adds alike when it writes the population; the body below it is what is compared
                    if (plan.IsInManagedIrPopulation && !RecursionCycles.IsRecursive(symbol, compilation))
                    {
                        population.Add(new PopulationEntry(where,
                            LegacyBodyIsGenerated(in plan, declaration, model, symbol)));
                    }
                }
            }
        }, everyKernelFile: true);
        return new CorpusScan([.. results], [.. population], watch.Elapsed);
    }

    private static bool LegacyBodyIsGenerated(in MethodEmissionPlan plan, MethodDeclarationSyntax declaration,
        SemanticModel model, IMethodSymbol symbol)
    {
        // The same options as the comparer, so both texts parse in the language version of the user's tree
        var options = (CSharpParseOptions)declaration.SyntaxTree.Options;
        var generated = SyntaxFactory.ParseCompilationUnit(
                "class Generated {\n" + MethodTranspiler.GenerateManagedVersionSource(in plan) + "\n}",
                options: options)
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .First();
        var legacy = IrManagedBodyComparer.WriteLegacy(declaration, model, symbol).Method;
        var legacyParsed = SyntaxFactory.ParseMemberDeclaration(
            ManagedStateMachineEmitter.ToSource(legacy.WithoutTrivia()), options: options);
        return legacyParsed is MethodDeclarationSyntax legacyMethod &&
               legacyMethod.GetBodyNode() is { } legacyBody && generated.GetBodyNode() is { } generatedBody &&
               SyntaxFactory.AreEquivalent(legacyBody.NormalizeWhitespace(), generatedBody.NormalizeWhitespace(),
                   topLevel: false);
    }

    private sealed record ScanResult(IrCorpusMethod Method, IrManagedBodyOutcome Outcome);

    private sealed record PopulationEntry(IrCorpusMethod Method, bool Same);

    private sealed record CorpusScan(IReadOnlyList<ScanResult> Results, IReadOnlyList<PopulationEntry> Population,
        TimeSpan Elapsed);
}
