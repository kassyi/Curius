#nullable enable
using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Compiler.Transpiler.Rules;
using Microsoft.CodeAnalysis.Text;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// An internal error of the transpiler (CURI0048) is reported at the node that failed, once per failure, and the other
/// kernels keep their code.
/// </summary>
[Category(TestCategory.Compiler)]
public class InternalErrorLocationTests
{
    // The transpiler throws on a call of a function named like the marker of a lowered suspending call
    // (CuriusInternalNames.SuspendingCall.ResumeCall) that wraps no call: it reads the call as one it wrote itself. The
    // call is the innermost node of the failure, so CURI0048 is reported at it. The source is not a file of TestCases/,
    // which the IR corpus tests would list.
    private const string KernelSource = """
        using Kassyi.Curius.Core;

        public static partial class InternalErrorLocationKernels
        {
            public static int __curius_resume(int value) => value;

            [GpuKernel]
            public static void FailingKernel(int[] data)
            {
                data[0] = 1;
                data[1] = __curius_resume(2);
            }

            [GpuDeviceFunction]
            public static int FailingFunction(int value)
            {
                return __curius_resume(value);
            }

            [GpuKernel]
            public static void GoodKernel(int[] data)
            {
                data[0] = 7;
            }
        }
        """;

    // A pass that rewrites the whole body, not one node, throws on this input (the reconvergence pass, on a continue after
    // a return in a loop that reaches Warp.ActiveMask), so no node is the place of the failure: CURI0048 is reported at
    // the name of the kernel. The input stands for "a throw in a whole-body pass" only while it throws. When it compiles
    // without an error, replace it with another input that makes a whole-body pass throw, or with a lowering pass that
    // takes an injected failure; the expected place stays the name of the method.
    private const string LoweringSource = """
        using Kassyi.Curius.Core;

        public static partial class InternalErrorLoweringKernels
        {
            [GpuKernel]
            public static void LoweringKernel(int[] d, int n)
            {
                while (n > 3)
                {
                    switch (n)
                    {
                        case 1:
                            return;
                            continue;
                        default:
                            switch (n)
                            {
                                case 4:
                                    continue;
                                default:
                                    d[0] = (int)Warp.ActiveMask();
                                    break;
                            }

                            break;
                    }
                }
            }
        }
        """;

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InternalError_ThrowInKernelBody_IsReportedAtTheCallThatFailed(string dialect)
    {
        var (line, column) = FindPosition(KernelSource, "__curius_resume(2)");

        var diagnostics = await KernelDiagnostics.RunAsync(KernelSource, dialect);

        var kernelError = Assert.Single(diagnostics, static d =>
            d.Id == CuriusDiagnostics.InternalCompilerError.Id && d.Message.Contains("'FailingKernel'", StringComparison.Ordinal));
        Assert.Equal(DiagnosticOrigin.Generator, kernelError.Origin);
        Assert.Equal((line, column), (kernelError.StartLine, kernelError.StartColumn));
        Assert.Contains("System.InvalidOperationException: A lowered resume call does not wrap a call to a device function.",
            kernelError.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InternalError_ThrowInDeviceFunctionBody_IsReportedAtTheCallThatFailed(string dialect)
    {
        var (line, column) = FindPosition(KernelSource, "__curius_resume(value)");

        var diagnostics = await KernelDiagnostics.RunAsync(KernelSource, dialect);

        var functionError = Assert.Single(diagnostics, static d =>
            d.Id == CuriusDiagnostics.InternalCompilerError.Id && d.Message.Contains("'FailingFunction'", StringComparison.Ordinal));
        Assert.Equal(DiagnosticOrigin.Generator, functionError.Origin);
        Assert.Equal((line, column), (functionError.StartLine, functionError.StartColumn));
    }

    // The generator assembles the native module only for an output directory, and the module holds the failed kernel,
    // which has no source
    [Theory]
    [InlineData("Cpu", "*.g.cpp")]
    [InlineData("Cuda", "*.g.cu")]
    [Scenario(TestScenario.SadPath)]
    public async Task InternalError_OfOneKernel_KeepsTheCodeOfTheOtherKernels(string dialect, string moduleFiles)
    {
        var compilation = RoslynTestUtility.CreateCompilation(KernelSource);
        var directory = Directory.CreateTempSubdirectory("curius-internal-error-");
        try
        {
            var options = new Dictionary<string, string>
            {
                ["build_property.IntermediateOutputPath"] = ".",
                ["build_property.MSBuildProjectDirectory"] = directory.FullName
            };

            var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect, options);

            Assert.DoesNotContain(run.Generator, static d => d.Id == "CS8785");
            Assert.Equal(2, run.Generator.Count(static d => d.Id == CuriusDiagnostics.InternalCompilerError.Id));
            var generated = string.Concat(run.Output.SyntaxTrees.Select(static t => t.ToString()));
            Assert.Contains("LaunchGoodKernel", generated, StringComparison.Ordinal);
            var module = Assert.Single(directory.GetFiles(moduleFiles));
            Assert.Contains("GoodKernel", await File.ReadAllTextAsync(module.FullName), StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InternalError_ThrowInAPassOverTheWholeBody_IsReportedAtTheNameOfTheKernel(string dialect)
    {
        var (line, column) = FindPosition(LoweringSource, "LoweringKernel(int[] d");

        var diagnostics = await KernelDiagnostics.RunAsync(LoweringSource, dialect);

        var error = Assert.Single(diagnostics, static d => d.Id == CuriusDiagnostics.InternalCompilerError.Id);
        Assert.Equal((line, column), (error.StartLine, error.StartColumn));
        Assert.Contains("'LoweringKernel'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void InternalError_ThrowWhileWritingSharedSources_IsReportedOnceWithoutLocation()
    {
        var compilation = RoslynTestUtility.CreateCompilation("class C { }");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new SharedSourcesFailureGenerator());

        driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        var error = Assert.Single(diagnostics);
        Assert.Equal(CuriusDiagnostics.InternalCompilerError.Id, error.Id);
        Assert.False(error.Location.IsInSource);
        Assert.Contains("'CuriusSharedCpuDeviceCode'", error.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void InternalError_ThrowWhileWritingAKernelClass_IsReportedOnceWithoutLocation()
    {
        var compilation = RoslynTestUtility.CreateCompilation("class C { }");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new EmissionFailureGenerator());

        driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);

        var error = Assert.Single(diagnostics);
        Assert.Equal(CuriusDiagnostics.InternalCompilerError.Id, error.Id);
        Assert.False(error.Location.IsInSource);
        Assert.StartsWith("Internal compiler error in Curius Transpiler while compiling '", error.GetMessage(),
            StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Visit_ExceptionOfANestedNode_IsRecordedAtTheInnermostNode()
    {
        var (model, parentheses, identifier) = ParseParenthesizedIdentifier();
        var failure = new FailureNode();
        var thrown = new InvalidOperationException("the rule failed");
        using var visitor = CreateVisitor(model, failure, new ThrowingRule(thrown));

        var caught = Assert.Throws<InvalidOperationException>(() => visitor.Visit(parentheses));

        Assert.Same(thrown, caught);
        Assert.Same(identifier, failure.Find(thrown));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Visit_InsufficientExecutionStack_StillReachesItsOwnHandler()
    {
        var (model, parentheses, identifier) = ParseParenthesizedIdentifier();
        var failure = new FailureNode();
        var thrown = new InsufficientExecutionStackException();
        using var visitor = CreateVisitor(model, failure, new ThrowingRule(thrown));

        var handler = Record.Exception(() => CatchAs<InsufficientExecutionStackException>(visitor, parentheses));

        Assert.Null(handler);
        Assert.Same(identifier, failure.Find(thrown));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Visit_OperationCanceled_StillReachesItsOwnHandler()
    {
        var (model, parentheses, identifier) = ParseParenthesizedIdentifier();
        var failure = new FailureNode();
        var thrown = new OperationCanceledException();
        using var visitor = CreateVisitor(model, failure, new ThrowingRule(thrown));

        var handler = Record.Exception(() => CatchAs<OperationCanceledException>(visitor, parentheses));

        Assert.Null(handler);
        Assert.Same(identifier, failure.Find(thrown));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Visit_WithoutAFailureNode_RethrowsTheSameException()
    {
        var (model, parentheses, _) = ParseParenthesizedIdentifier();
        var thrown = new InvalidOperationException("the rule failed");
        using var visitor = CreateVisitor(model, null, new ThrowingRule(thrown));

        var caught = Assert.Throws<InvalidOperationException>(() => visitor.Visit(parentheses));

        Assert.Same(thrown, caught);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FailureNode_ExceptionOfAnotherNode_IsNotFoundForTheEarlierOne()
    {
        var (_, parentheses, identifier) = ParseParenthesizedIdentifier();
        var failure = new FailureNode();
        var first = new InvalidOperationException("first");
        var second = new InvalidOperationException("second");

        Assert.False(failure.Record(identifier, first));
        Assert.False(failure.Record(parentheses, first));
        Assert.False(failure.Record(parentheses, second));

        Assert.Null(failure.Find(first));
        Assert.Same(parentheses, failure.Find(second));
    }

    // The exception reaches the handler of its own type with the stack of the visits that it left, never one of the
    // catch clauses of a wider type that the filters sit beside
    private static void CatchAs<TException>(RoslynToCudaVisitor visitor, SyntaxNode node)
        where TException : Exception
    {
        try
        {
            visitor.Visit(node);
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail("The visit did not throw.");
    }

    private static RoslynToCudaVisitor CreateVisitor(SemanticModel model, FailureNode? failure, ISyntaxNodeTranspilerRule rule)
    {
        var registry = new TranspilerRuleRegistry();
        registry.Register(SyntaxKind.ParenthesizedExpression, new ForwardingRule());
        registry.Register(SyntaxKind.IdentifierName, rule);
        var visitor = RoslynToCudaVisitor.Rent(new StandardCppDialect(), model);
        visitor.Context.RuleRegistry = registry;
        visitor.Context.Emitter.FailureNode = failure;
        return visitor;
    }

    private static (SemanticModel Model, ParenthesizedExpressionSyntax Parentheses, IdentifierNameSyntax Identifier)
        ParseParenthesizedIdentifier()
    {
        var compilation = RoslynTestUtility.CreateCompilation("class C { int M(int a) => (a); }");
        var tree = compilation.SyntaxTrees.Last();
        var parentheses = tree.GetRoot().DescendantNodes().OfType<ParenthesizedExpressionSyntax>().Single();
        return (compilation.GetSemanticModel(tree), parentheses, (IdentifierNameSyntax)parentheses.Expression);
    }

    private static (int Line, int Column) FindPosition(string source, string text)
    {
        var offset = source.IndexOf(text, StringComparison.Ordinal);
        Assert.True(offset >= 0, text);
        var position = SourceText.From(source).Lines.GetLinePosition(offset);
        return (position.Line + 1, position.Character + 1);
    }

    private sealed class ThrowingRule(Exception exception) : ISyntaxNodeTranspilerRule
    {
        public void Transpile(SyntaxNode node, ref TranspileContext context) => throw exception;
    }

    private sealed class ForwardingRule : ISyntaxNodeTranspilerRule
    {
        public void Transpile(SyntaxNode node, ref TranspileContext context) =>
            context.Visitor.Visit(((ParenthesizedExpressionSyntax)node).Expression);
    }

    // Writes the shared sources from a device function result that was never built (no frame name), which the writer
    // cannot do
    private sealed class SharedSourcesFailureGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (spc, _) =>
                GpuKernelGenerator.EmitSharedSources(spc, [default], default,
                    new GeneratorConfig("Cpu", true, null), hasKernels: true, kernels: ("", false)));
    }

    // Writes the wrapper of a kernel class from a model that holds nothing, which the writer cannot do
    private sealed class EmissionFailureGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, static (spc, _) =>
                GpuKernelGenerator.EmitKernelClass(spc, default, new HostEmitOptions(default, "Module")));
    }
}
