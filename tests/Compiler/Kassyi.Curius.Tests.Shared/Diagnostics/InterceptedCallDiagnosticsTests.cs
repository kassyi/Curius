#nullable enable
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A call in GPU code that an interceptor replaces: C# runs the interceptor, Curius would translate the original
/// method. The generated interceptor of another generator is invisible to Curius, so the call is an error.
/// </summary>
[Category(TestCategory.Compiler)]
public class InterceptedCallDiagnosticsTests
{
    private const string Case = "Diagnostics/InterceptedCalls.cs";
    private const string InterceptorNamespace = "InterceptedCallInterceptors";

    private const string AttributeDeclaration = """
        namespace System.Runtime.CompilerServices
        {
            [System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = true)]
            internal sealed class InterceptsLocationAttribute(int version, string data) : System.Attribute
            {
            }
        }
        """;

    // The invocations of Add in source order: the device function (0), the host method (1) and the kernel (2)
    private static InvocationExpressionSyntax[] AddCalls(SyntaxTree tree) =>
        tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(static call => call.Expression is IdentifierNameSyntax { Identifier.ValueText: "Add" })
            .ToArray();

    // The compilation of the case plus a tree with one interceptor of Add for each invocation of <calls>
    private static (CSharpCompilation Compilation, InvocationExpressionSyntax[] Calls) Intercept(int[] callNumbers)
    {
        var source = RoslynTestUtility.ReadTestCase(Case);
        var plain = RoslynTestUtility.CreateCompilation(source);
        var tree = plain.SyntaxTrees.Last();
        var model = plain.GetSemanticModel(tree);
        var calls = AddCalls(tree);
        var attributes = new StringBuilder();
        for (var i = 0; i < callNumbers.Length; i++)
        {
            var location = model.GetInterceptableLocation(calls[callNumbers[i]])
                           ?? throw new InvalidOperationException("The call cannot be intercepted.");
            attributes.AppendLine(location.GetInterceptsLocationAttributeSyntax());
            attributes.AppendLine($"public static int Subtract{i}(int a, int b) => a - b;");
        }

        var interceptors = $"namespace {InterceptorNamespace} {{ public static class Replacements {{ {attributes} }} }}"
                           + AttributeDeclaration;
        var options = ((CSharpParseOptions)tree.Options).WithFeatures(
            [new KeyValuePair<string, string>("InterceptorsNamespaces", InterceptorNamespace)]);
#pragma warning disable RS0030 // The interceptor tree needs the InterceptorsNamespaces feature of the parse options
        var interceptorTree = CSharpSyntaxTree.ParseText(interceptors, options, "Interceptors.cs");
#pragma warning restore RS0030
        // The same text with the same path, so the locations that the attributes name still match; every tree of a
        // compilation has the same features
        var withFeatures = plain;
        SyntaxTree featureTree = tree;
        foreach (var existing in plain.SyntaxTrees)
        {
            var replaced = existing.WithRootAndOptions(existing.GetRoot(), options);
            withFeatures = withFeatures.ReplaceSyntaxTree(existing, replaced);
            if (existing == tree)
            {
                featureTree = replaced;
            }
        }

        return (withFeatures.AddSyntaxTrees(interceptorTree), AddCalls(featureTree));
    }

    private static CSharpParseOptions ParseOptionsOf(Compilation compilation) =>
        (CSharpParseOptions)compilation.SyntaxTrees.First().Options;

    private static (DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn) RangeOf(
        InvocationExpressionSyntax call, DiagnosticOrigin origin)
    {
        var span = call.GetLocation().GetLineSpan().Span;
        return (origin, span.Start.Line + 1, span.Start.Character + 1, span.End.Line + 1, span.End.Character + 1);
    }

    // Calls 0 (device function) and 2 (kernel) of the case are in GPU code, call 1 is in a host method
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Call_InterceptedInGpuCode_ReportsAtTheCall(string dialect)
    {
        var (compilation, calls) = Intercept([0, 1, 2]);

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect,
            parseOptions: ParseOptionsOf(compilation));

        var reported = run.Analyzer
            .Where(static d => d.Id == CuriusDiagnostics.InterceptedCallInGpuCode.Id)
            .Select(static d => ReportedDiagnostic.From(Analyzer, d))
            .Select(static d => (d.Origin, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .Order()
            .ToList();
        Assert.Equal([RangeOf(calls[0], Analyzer), RangeOf(calls[2], Analyzer)], reported.Order().ToList());
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task Call_NotIntercepted_ReportsNothing(string dialect)
    {
        var run = await KernelDiagnostics.RunCompilationAsync(
            RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(Case)), dialect);

        Assert.DoesNotContain(run.Analyzer, static d => d.Id == CuriusDiagnostics.InterceptedCallInGpuCode.Id);
        Assert.DoesNotContain(run.Generator, static d => d.Id == CuriusDiagnostics.InterceptedCallInGpuCode.Id);
    }

    // A call of a host method is not translated, so intercepting it changes nothing for Curius
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public async Task Call_InterceptedInHostCodeOnly_ReportsNothing()
    {
        var (compilation, _) = Intercept([1]);

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu",
            parseOptions: ParseOptionsOf(compilation));

        Assert.DoesNotContain(run.Analyzer, static d => d.Id == CuriusDiagnostics.InterceptedCallInGpuCode.Id);
        Assert.Empty(KernelDiagnostics.FindStatedFailures(run));
    }

    // The generator sees the hand-written interceptor and states the failure in its output
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    public async Task Call_InterceptedByASourceInterceptor_GeneratorStatesTheFailure()
    {
        var (compilation, _) = Intercept([2]);

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu",
            parseOptions: ParseOptionsOf(compilation));

        var failures = KernelDiagnostics.FindStatedFailures(run);
        var inputTrees = run.Input.SyntaxTrees.ToHashSet();
        var generatedTrees = string.Join(", ", run.Output.SyntaxTrees
            .Where(tree => !inputTrees.Contains(tree)).Select(static tree => tree.FilePath + ":" + tree.Length));
        Assert.True(failures.Any(static f => f.Failure.EndsWith(": " + CuriusDiagnostics.InterceptedCallInGpuCode.Id,
                StringComparison.Ordinal) && f.IsReported),
            $"stated: [{string.Join("; ", failures)}]; generator: [{string.Join("; ", run.Generator.Select(static d => d.Id))}]; " +
            $"analyzer: [{string.Join("; ", run.Analyzer.Select(static d => d.Id).Distinct())}]; generated: [{generatedTrees}]");
    }
}
