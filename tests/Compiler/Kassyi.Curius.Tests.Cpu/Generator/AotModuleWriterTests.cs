#nullable enable
using System.Collections.Immutable;
using Kassyi.Curius.Compiler.Aot;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Compiler.ErrorSites;
using Kassyi.Curius.Compiler.Helpers;
using Kassyi.Curius.Compiler.Models;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// What <see cref="AotModuleWriter"/> does when the module goes to no file: it still reports, and assembles no text.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class AotModuleWriterTests
{
    private const uint SiteId = 100;

    // No output directory, and an IDE worker, whose directory must stay untouched. The kernels have no source (null), so
    // assembling the module would throw.
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("never-written", true)]
    public void Write_ModuleGoesToNoFile_ReportsTheSiteCollisionAndAssemblesNothing(string? directory, bool isDesignTime)
    {
        var generator = new WriterGenerator(
            new AotTarget("TestModule", isDesignTime),
            new GeneratorConfig("Cpu", false, directory),
            [KernelWithSite("First.cs"), KernelWithSite("Second.cs")]);

        var result = Run(generator);

        Assert.Null(result.Exception);
        var collision = Assert.Single(result.Diagnostics);
        Assert.Equal(CuriusDiagnostics.ErrorSiteIdCollision.Id, collision.Id);
        Assert.False(Directory.Exists("never-written"));
    }

    private static TranspiledKernelResult KernelWithSite(string file) => default(TranspiledKernelResult) with
    {
        ErrorSites = ImmutableArray.Create(new ErrorSiteEntry(SiteId, file, 10, 5, "Kernel", "Error")).AsEquatableArray()
    };

    private static GeneratorRunResult Run(IIncrementalGenerator generator) =>
        CSharpGeneratorDriver.Create(generator)
            .RunGenerators(CSharpCompilation.Create("TestModule"))
            .GetRunResult()
            .Results.Single();

    private sealed class WriterGenerator(
        AotTarget target,
        GeneratorConfig config,
        ImmutableArray<TranspiledKernelResult> kernels) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (output, _) =>
                AotModuleWriter.Write(output, target, kernels, [], default, config));
    }
}
