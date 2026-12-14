#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Compiler.Diagnostics.Kernel;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// Analyzer and static-analysis tests pinning current behavior for open issues (#926, #1082)
/// and regression coverage for barrier reachability and grid-stride loop barrier diagnostics (#490).
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class PendingBugsAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_barrierAnalyzer = new();
    private static readonly GpuKernelAnalyzer s_kernelAnalyzer = new();

    // #926: Expect IsRecursiveSuspendingFunction to return true and 3 CURI0061 diagnostics to be reported once ReducedFrom is normalized.
    [Fact(Skip = "#926: Extension-form recursion does not recognize recursive suspending functions.")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecursiveExtensionDeviceFunction_DirectRecursionToBarrier_ReportsCURI0061()
    {
        var (compilation, tree, model) =
            RoslynTestUtility.GetTestCaseContext("Analyzers/PendingBugs/RecursiveExtensionBarrierKernels.cu.cs");

        var methodSyntaxes = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .ToDictionary(m => m.Identifier.ValueText);

        var methods = methodSyntaxes
            .ToDictionary(
                kvp => kvp.Key,
                kvp => model.GetDeclaredSymbol(kvp.Value) ?? throw new InvalidOperationException($"No symbol for {kvp.Key}.")
            );

        Assert.True(SuspensionAnalysis.IsRecursiveSuspendingFunction(methods["DirectRec"], compilation));
        Assert.True(SuspensionAnalysis.IsRecursiveSuspendingFunction(methods["MutualA"], compilation));
        Assert.True(SuspensionAnalysis.IsRecursiveSuspendingFunction(methods["MutualB"], compilation));

        var diagnostics = await TestAnalyzer(
                "Analyzers/PendingBugs/RecursiveExtensionBarrierKernels.cu.cs",
                s_barrierAnalyzer)
            .GetDiagnosticsAsync();

        var curi0061 = diagnostics
            .Where(d => d.Id == CuriusDiagnostics.RecursiveDeviceFunctionBarrierProhibited.Id)
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToArray();

        Assert.Equal(3, curi0061.Length);
        Assert.All(curi0061, d => Assert.Equal(CuriusDiagnostics.RecursiveDeviceFunctionBarrierProhibited.Id, d.Id));

        var expectedDirect = methodSyntaxes["DirectRec"].Identifier.GetLocation().GetLineSpan();
        var expectedMutualA = methodSyntaxes["MutualA"].Identifier.GetLocation().GetLineSpan();
        var expectedMutualB = methodSyntaxes["MutualB"].Identifier.GetLocation().GetLineSpan();

        Assert.Equal(expectedDirect.Span, curi0061[0].Location.GetLineSpan().Span);
        Assert.Equal(expectedMutualA.Span, curi0061[1].Location.GetLineSpan().Span);
        Assert.Equal(expectedMutualB.Span, curi0061[2].Location.GetLineSpan().Span);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MutualRecursionBarrierReachability_TraversalOrder_IsOrderIndependent()
    {
        var source = RoslynTestUtility.ReadTestCase(
            "Analyzers/PendingBugs/MutualRecursionBarrierOrderKernels.cu.cs");

        // Fresh compilation 1: query CycleA first, then CycleB
        var compAB = RoslynTestUtility.CreateCompilation(source);
        var treeAB = compAB.SyntaxTrees.Last();
        var modelAB = compAB.GetSemanticModel(treeAB);
        var methodsAB = treeAB.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Select(m => modelAB.GetDeclaredSymbol(m))
            .OfType<IMethodSymbol>()
            .ToDictionary(m => m.Name);

        var aFirstA = SuspensionAnalysis.ReachesBlockBarrier(methodsAB["CycleA"], compAB);
        var aFirstB = SuspensionAnalysis.ReachesBlockBarrier(methodsAB["CycleB"], compAB);
        var aFirstEntryA = SuspensionAnalysis.IsSuspendingFunction(methodsAB["EntryToA"], compAB);
        var aFirstEntryB = SuspensionAnalysis.IsSuspendingFunction(methodsAB["EntryToB"], compAB);

        // Fresh compilation 2: query CycleB first, then CycleA
        var compBA = RoslynTestUtility.CreateCompilation(source);
        var treeBA = compBA.SyntaxTrees.Last();
        var modelBA = compBA.GetSemanticModel(treeBA);
        var methodsBA = treeBA.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Select(m => modelBA.GetDeclaredSymbol(m))
            .OfType<IMethodSymbol>()
            .ToDictionary(m => m.Name);

        var bFirstB = SuspensionAnalysis.ReachesBlockBarrier(methodsBA["CycleB"], compBA);
        var bFirstA = SuspensionAnalysis.ReachesBlockBarrier(methodsBA["CycleA"], compBA);
        var bFirstEntryB = SuspensionAnalysis.IsSuspendingFunction(methodsBA["EntryToB"], compBA);
        var bFirstEntryA = SuspensionAnalysis.IsSuspendingFunction(methodsBA["EntryToA"], compBA);

        Assert.True(aFirstA);
        Assert.True(aFirstB);
        Assert.True(aFirstEntryA);
        Assert.True(aFirstEntryB);
        Assert.Equal((bFirstA, bFirstB, bFirstEntryA, bFirstEntryB), (aFirstA, aFirstB, aFirstEntryA, aFirstEntryB));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task SyncThreads_InGridStrideLoop_ReportsCURI0037()
    {
        var (_, tree, _) =
            RoslynTestUtility.GetTestCaseContext("Analyzers/PendingBugs/GridStrideLoopBarrierKernels.cu.cs");

        var syncThreadsInvocation = tree.GetRoot()
            .DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Single(inv => inv.Expression is MemberAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax { Identifier.ValueText: "Gpu" },
                Name.Identifier.ValueText: "SyncThreads"
            });
        var expectedSpan = syncThreadsInvocation.GetLocation().GetLineSpan();

        var diagnostics = await TestAnalyzer(
                "Analyzers/PendingBugs/GridStrideLoopBarrierKernels.cu.cs",
                s_barrierAnalyzer)
            .GetDiagnosticsAsync();

        var curi0037 = diagnostics
            .Where(d => d.Id == CuriusDiagnostics.DivergentBarrierProhibited.Id)
            .ToArray();
        var curi0062 = diagnostics
            .Where(d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id)
            .ToArray();

        var diagnostic = Assert.Single(curi0037);
        Assert.Equal(CuriusDiagnostics.DivergentBarrierProhibited.Id, diagnostic.Id);
        Assert.Equal(expectedSpan.Span, diagnostic.Location.GetLineSpan().Span);
        Assert.Empty(curi0062);
    }

    // #1082: ToArray() and CopyTo(Span<T>) have no device function and report CURI0003 at their call; SumSequential() adds
    // in order as Sum does in one thread, and is supported
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task StackLinqTerminals_HostOnlyMethodsInKernel_ReportsCURI0003()
    {
        var (_, tree, _) =
            RoslynTestUtility.GetTestCaseContext("Analyzers/PendingBugs/HostOnlyStackLinqProhibitedKernels.cu.cs");

        var invocations = tree.GetRoot()
            .DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(inv => inv.Expression is MemberAccessExpressionSyntax ma &&
                          (ma.Name.Identifier.ValueText == "ToArray" ||
                           ma.Name.Identifier.ValueText == "CopyTo"))
            .OrderBy(inv => inv.SpanStart)
            .ToArray();

        Assert.Equal(2, invocations.Length);

        var diagnostics = await TestAnalyzer(
                "Analyzers/PendingBugs/HostOnlyStackLinqProhibitedKernels.cu.cs",
                s_kernelAnalyzer)
            .GetDiagnosticsAsync();

        var curi0003 = diagnostics
            .Where(d => d.Id == CuriusDiagnostics.UnsupportedSyntax.Id)
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToArray();

        Assert.Equal(2, curi0003.Length);
        Assert.All(curi0003, d => Assert.Equal(CuriusDiagnostics.UnsupportedSyntax.Id, d.Id));
        Assert.Equal(invocations[0].GetLocation().GetLineSpan().Span, curi0003[0].Location.GetLineSpan().Span);
        Assert.Equal(invocations[1].GetLocation().GetLineSpan().Span, curi0003[1].Location.GetLineSpan().Span);
    }
}
