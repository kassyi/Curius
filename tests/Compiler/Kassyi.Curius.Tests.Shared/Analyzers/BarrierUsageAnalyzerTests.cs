using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Kassyi.Curius.Compiler;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Compiler.Diagnostics.Kernel;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class BarrierUsageAnalyzerTests : TranspilerTestBase
{
    private static readonly BarrierUsageAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task UniformBarriers_SynchronizedKernel_HasNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/UniformBarrierKernels.cu.cs", s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task DivergentBarrier_ThreadIdBranch_ReportsWarning()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/DivergentBarrierKernels.cu.cs");

        // Every divergent branch is a warning, also tid % 2: whether it diverges depends on the launch (#772 review)
        Assert.Equal(
            [
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 14, 13, 14, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 32, 13, 32, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 47, 17, 47, 34)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ExceptionHandling_InKernel_ReportsCURI0038()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/ExceptionHandlingInKernelKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0038");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierRefStruct_VariableDeclaration_ReportsCURI0039()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierRefStructKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0039");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierGoto_Statement_ReportsCURI0040()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierGotoKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0040");
    }

    // The example of the CURI0040 page: the jump crosses a call to a device function that reaches a barrier
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task GotoAcrossSuspendingCall_Statement_ReportsCURI0040OnGoto()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/CrossSuspendingCallGotoKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        var diagnostic = Assert.Single(diagnostics, static d => d.Id == CuriusDiagnostics.CrossBarrierGotoProhibited.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        var span = diagnostic.Location.GetLineSpan();
        Assert.Equal((20, 12), (span.StartLinePosition.Line, span.StartLinePosition.Character));
        Assert.Equal((20, 22), (span.EndLinePosition.Line, span.EndLinePosition.Character));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task CrossBarrierLocalPointer_Declaration_ReportsCURI0041()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/CrossBarrierLocalPointerKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0041");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ExternalBarrierCall_DirectCall_ReportsCURI0042()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/ExternalBarrierCallKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0042");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task FixedBlockBarrier_Statement_ReportsCURI0043()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/FixedBlockBarrierKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0043");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task ByRefAndRefStruct_KernelParameters_HasNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/KernelParameterRefStructKernels.cu.cs", s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RecursiveBarrier_DirectOrIndirectCall_ReportsCURI0045()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/RecursiveLocalFunctionBarrierKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0045");
    }

    // Mutual recursion and recursion through a method group count as recursion, as a direct call does
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task LocalFunctionBarriers_MutualAndMethodGroupRecursion_ReportsCURI0045()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/MutualRecursiveLocalFunctionBarrierKernels.cu.cs", s_analyzer)
            .GetDiagnosticsAsync();

        // mutant: IsRecursiveLocalFunction follows only direct calls (the check before this change): 0 reports
        Assert.Equal(2, diagnostics.Count(static d => d.Id == "CURI0045"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task DeviceFunctionBarriers_NonRecursiveCalls_HasNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/NonRecursiveDeviceFunctionBarrierKernels.cu.cs", s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task DirectlyRecursiveDeviceFunctionBarrier_CallCycle_ReportsCURI0061()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/RecursiveDeviceFunctionBarrierKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0061");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task MutuallyRecursiveDeviceFunctionBarrier_MutualRecursion_ReportsCURI0061()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/MutuallyRecursiveDeviceFunctionBarrierKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0061");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task DivergentCallToBarrierDeviceFunction_DivergentBranch_ReportsCURI0083()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/DivergentSuspendingCallKernels.cu.cs");

        // tid == 0 diverges in any launch with two threads in X, but not in one whose X width is 1: a warning
        Assert.Equal(
            [
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 20, 13, 20, 27)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task DivergentBarrierInDeviceFunction_BranchInsideCallee_ReportsCURI0083()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/DivergentBarrierInDeviceFunctionKernels.cu.cs");

        // tid < 16 depends on the block width
        Assert.Equal(
            [
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 13, 13, 13, 30)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task DivergentCallReachingBarrierTwoLevelsDeep_NestedCalls_ReportsCURI0083()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/DivergentNestedSuspendingCallKernels.cu.cs");

        // tid < 16 depends on the block width
        Assert.Equal(
            [
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 26, 13, 26, 32)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierDeviceFunctionOnRightOfShortCircuit_ShortCircuitExpression_ReportsCURI0083()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/ShortCircuitSuspendingCallKernels.cu.cs");

        // tid < 16 depends on the block width
        Assert.Equal(
            [
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 19, 43, 19, 59)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefStructAcrossSuspendingCallInDeviceFunction_DeviceScope_ReportsCURI0039()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/CrossSuspendingCallRefStructKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0039");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ThreadVariantConditions_ThreadDependentBranches_ReportsWarnings()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/ThreadVariantConditionKernels.cu.cs");

        // One warning per kernel: a derived local (lane == 0), a conditionally assigned local, a thread-stride loop and
        // Gpu.LaneId() < 16
        Assert.Equal(
            [
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 16, 13, 16, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 36, 13, 36, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 51, 13, 51, 30),
                (CuriusDiagnostics.LaunchDependentDivergentBarrier.Id, 65, 13, 65, 30)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task UniformConditions_ThreadInvariantExpressions_HasNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/UniformConditionBarrierKernels.cu.cs", s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task DeviceFunctionRefParametersAndWarpOnlyBranch_UniformExecution_HasNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/DeviceFunctionRefParameterBarrierKernels.cu.cs", s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("SuspendingCallInLambdaKernels.cu.cs")]
    [InlineData("SuspendingCallInLocalFunctionKernels.cu.cs")]
    [InlineData("SuspendingCallInSwitchExpressionKernels.cu.cs")]
    [InlineData("RefReturnArgumentKernels.cu.cs")]
    public async Task SuspendingCallInUnsupportedContext_ConditionalBranch_ReportsCURI0062(string testCase)
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/" + testCase, s_analyzer)
                               .ReportsErrorsAsync("CURI0062");
    }

    // A warp shuffle is a split point of the CPU state machine only in the statements of the body, the operands of '?:',
    // '&&' and '||' and a Gpu.ForUnroll or Gpu.GridStrideLoop body; anywhere else it is reported like a call that
    // suspends (#1274)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task WarpShuffleInUnsplitContext_CpuDialect_ReportsCURI0062()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/WarpShuffleInUnsplitContextKernels.cu.cs", "Cpu");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 24, 22, 24, 66),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 38, 45, 38, 84),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 60, 18, 60, 70),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 72, 25, 72, 65),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 83, 30, 83, 75),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 92, 31, 92, 74)
            ],
            actual);

        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/WarpShuffleInUnsplitContextKernels.cu.cs", s_analyzer)
            .WithDialect("Cpu")
            .GetDiagnosticsAsync();
        Assert.All(diagnostics, static d => Assert.Contains("' is a warp shuffle, so it cannot be called ",
            d.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    // A using or fixed statement and the scope of a using declaration are not flattened by the CPU lowering, so a warp
    // shuffle, vote or reduction there is not split (#1172); a vote in a local function is not split either (#845). A
    // Gpu.GridStrideLoop body is (#1091)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task WarpExchangeInScope_CpuDialect_ReportsCURI0062()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/WarpExchangeInScopeKernels.cu.cs", "Cpu");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 28, 17, 28, 62),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 40, 23, 40, 75),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 50, 22, 50, 58),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 58, 31, 58, 70)
            ],
            actual);

        var messages = (await GeneratorTestRunner
                .TestAnalyzer("Analyzers/BarrierUsage/WarpExchangeInScopeKernels.cu.cs", s_analyzer)
                .WithDialect("Cpu")
                .GetDiagnosticsAsync())
            .OrderBy(static d => d.Location.SourceSpan.Start)
            .Select(static d => d.GetMessage(CultureInfo.InvariantCulture))
            .ToArray();
        Assert.Contains("in a using statement", messages[0], StringComparison.Ordinal);
        Assert.Contains("in the scope of a using declaration", messages[1], StringComparison.Ordinal);
        Assert.Contains("in a fixed statement", messages[2], StringComparison.Ordinal);
        Assert.Contains("in a local function", messages[3], StringComparison.Ordinal);
    }

    // The context of CURI0062 names the place: each call reports the text of its own place, written out here, so a
    // place that answers with the text of another fails. The receiver context is read by
    // ReselectedReceiverStructCallWithSuspendingArg_CpuAndCuda_ReportsCuri0062
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task SuspendingCallContext_SwitchArmWhenClauseAndByReferenceArgument_NamesThePlaceInTheMessage()
    {
        var shuffles = (await GeneratorTestRunner
                .TestAnalyzer("Analyzers/BarrierUsage/WarpShuffleInUnsplitContextKernels.cu.cs", s_analyzer)
                .WithDialect("Cpu")
                .GetDiagnosticsAsync())
            .Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id)
            .OrderBy(static d => d.Location.SourceSpan.Start)
            .Select(static d => d.GetMessage(CultureInfo.InvariantCulture))
            .ToArray();
        var byReference = Assert.Single(await GeneratorTestRunner
                .TestAnalyzer("Analyzers/BarrierUsage/RefReturnArgumentKernels.cu.cs", s_analyzer)
                .GetDiagnosticsAsync(),
            static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id);

        Assert.Equal(6, shuffles.Length);
        Assert.Contains(" cannot be called in a switch expression arm", shuffles[2], StringComparison.Ordinal);
        Assert.Contains(" cannot be called in a 'when' clause", shuffles[3], StringComparison.Ordinal);
        Assert.Contains(" cannot be called with a by-reference argument that a call, a property or a ref conditional " +
                        "selects", byReference.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task WarpExchangeInScope_CudaDialect_ProducesNoDiagnostics()
    {
        Assert.Empty(await RunAsync("Analyzers/BarrierUsage/WarpExchangeInScopeKernels.cu.cs", "Cuda"));
    }

    // Gpu.SyncGrid splits the CPU state machine too, and the lowering does not flatten a using or fixed statement or
    // the scope of a using declaration, so the call there is not split: the native build fails on the unsplit call,
    // and the managed build throws. A goto across the barrier, a barrier before the declaration, in a body or in a
    // lambda (CURI0037) is not reported
    // mutant: leaving GridBarrier out of the using / fixed cases of FindUnsupportedContext reports nothing
    private const string GridBarrierInScopeKernels = "Analyzers/BarrierUsage/GridBarrierInScopeKernels.cu.cs";

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task GridBarrierInScope_CpuDialect_ReportsCURI0062()
    {
        var actual = await RunReportedAsync(GridBarrierInScopeKernels, "Cpu");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 25, 13, 25, 27),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 35, 9, 35, 23),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 45, 13, 45, 27),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 56, 13, 56, 44),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 67, 13, 67, 57),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 77, 13, 77, 27),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 164, 9, 164, 23)
            ],
            actual);

        var messages = (await GeneratorTestRunner
                .TestAnalyzer(GridBarrierInScopeKernels, s_analyzer)
                .WithDialect("Cpu")
                .GetDiagnosticsAsync())
            .Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id)
            .OrderBy(static d => d.Location.SourceSpan.Start)
            .Select(static d => d.GetMessage(CultureInfo.InvariantCulture))
            .ToArray();
        Assert.Contains("in a using statement", messages[0], StringComparison.Ordinal);
        Assert.Contains("in the scope of a using declaration", messages[1], StringComparison.Ordinal);
        Assert.Contains("in a fixed statement", messages[2], StringComparison.Ordinal);
        Assert.All(messages, static message => Assert.Contains("is a grid barrier", message, StringComparison.Ordinal));
    }

    // CUDA runs the barrier where it stands, as it does a warp shuffle
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task GridBarrierInScope_CudaDialect_ProducesNoCURI0062()
    {
        Assert.Empty(await RunReportedAsync(GridBarrierInScopeKernels, "Cuda"));
    }

    // A lambda or local function that holds Gpu.SyncGrid is CURI0037 in every dialect, so CURI0062 does not repeat it
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task GridBarrierInLambda_UsingAround_ReportsCURI0037Only(string dialect)
    {
        var all = await RunAsync(GridBarrierInScopeKernels, dialect);

        Assert.Contains(all, static d => d.Id == CuriusDiagnostics.DivergentBarrierProhibited.Id && d.StartLine == 139);
        Assert.DoesNotContain(all, static d =>
            d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id && d.StartLine is >= 134 and <= 142);
    }

    // mutant: FindUnsupportedContext returns the scope before it looks for the function around it (CURI0062 as well)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task GridBarrierInLambda_ScopeInside_ReportsCURI0037Only(string dialect)
    {
        var all = await RunAsync(GridBarrierInScopeKernels, dialect);

        Assert.Equal(
            [184, 190, 199],
            all.Where(static d => d.Id == CuriusDiagnostics.DivergentBarrierProhibited.Id && d.StartLine >= 178)
                .Select(static d => d.StartLine)
                .Order());
        Assert.DoesNotContain(all, static d =>
            d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id && d.StartLine >= 178);
    }

    // The same kernels with both CPU paths on stacks: a cooperative kernel still runs as a state machine on the
    // native path until its cooperative launch runs on stacks, so the build fails the same way
    // mutant: asking only whether both models are Stack, not whether the kernel is stack-only, reports 0
    [Theory]
    [InlineData("", "", 1)]
    [InlineData("Stack", "", 1)]
    [InlineData("", "Stack", 1)]
    [InlineData("Stack", "Stack", 1)]
    [Scenario(TestScenario.Boundary)]
    public async Task GridBarrierInUsing_CooperativeKernelOnBothStackModels_IsStillReported(
        string nativeModel,
        string managedModel,
        int expectedCount)
    {
        const string Source = """
            using System;
            using Kassyi.Curius.Core;

            namespace GridBarrierStackOnly;

            public struct Scope : IDisposable
            {
                public void Dispose()
                {
                }
            }

            public static partial class Kernels
            {
                [GpuKernel(Cooperative = true)]
                public static void Sync(int[] data)
                {
                    using (var scope = new Scope())
                    {
                        Gpu.SyncGrid();
                        data[ThreadIndex.X] = 1;
                    }
                }
            }
            """;

        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var options = new Dictionary<string, string>();
        if (nativeModel.Length > 0)
        {
            options["build_property.CuriusNativeBarrierModel"] = nativeModel;
        }

        if (managedModel.Length > 0)
        {
            options["build_property.CuriusManagedBarrierModel"] = managedModel;
        }

        var diagnostics = await compilation
            .WithAnalyzers([s_analyzer], new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider("Cpu", options)))
            .GetAnalyzerDiagnosticsAsync();

        Assert.Equal(expectedCount,
            diagnostics.Count(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id));
    }

    // CUDA runs a warp shuffle where it stands, so a project built only for CUDA has no CPU path to split and accepts
    // every shuffle of the same kernels
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task WarpShuffleInUnsplitContext_CudaDialect_ProducesNoDiagnostics()
    {
        Assert.Empty(await RunAsync("Analyzers/BarrierUsage/WarpShuffleInUnsplitContextKernels.cu.cs", "Cuda"));
    }

    // The CPU paths hoist a split in the initializer of a creation with a collection initializer to the start of the
    // statement, before the values, Add calls and constructor that C# evaluates first, also in an object initializer
    // around or inside the collection; CUDA does not split. Until the CPU paths run one stack per GPU thread (#2105)
    // such a split is reported, and a split that is the first value of its creation (a member value or an element
    // creation included, after constants only) is not
    private const string CollectionInitializerKernels =
        "Analyzers/BarrierUsage/SuspendingCallInCollectionInitializerKernels.cu.cs";

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task SuspendingCallInCollectionInitializer_ValueBeforeTheCall_ReportsCURI0062()
    {
        var actual = await RunAsync(CollectionInitializerKernels, "Cpu");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 83, 41, 83, 53),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 84, 51, 84, 63),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 85, 47, 85, 59),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 86, 68, 86, 80),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 87, 47, 87, 59),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 88, 42, 88, 77),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 89, 74, 89, 86),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 90, 85, 90, 97),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 91, 71, 91, 83),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 92, 72, 92, 84)
            ],
            actual);

        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer(CollectionInitializerKernels, s_analyzer)
            .WithDialect("Cpu")
            .GetDiagnosticsAsync();
        Assert.All(diagnostics, static d => Assert.Contains(
            "in the initializer of a creation with a collection initializer, where C# evaluates another value",
            d.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal));
    }

    // A call of a device function that reaches a barrier is reported for every target; a warp shuffle written in
    // place only where the CPU paths are built
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task SuspendingCallInCollectionInitializer_CudaDialect_ReportsDeviceFunctionCallsOnly()
    {
        var actual = await RunAsync(CollectionInitializerKernels, "Cuda");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 83, 41, 83, 53),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 84, 51, 84, 63),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 85, 47, 85, 59),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 86, 68, 86, 80),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 87, 47, 87, 59),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 89, 74, 89, 86),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 90, 85, 90, 97),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 91, 71, 91, 83),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 92, 72, 92, 84)
            ],
            actual);
    }

    // A reference into the result of a call cannot be kept across a resume, also through a member access, parentheses or
    // an in parameter without the keyword (#788 review), nor a ref conditional, with or without the keyword and in
    // parentheses, nor an element of an inline array that a call returns (#1585; #927 is to keep the reference
    // instead). Variables stay allowed: an element of an inline array local, and what a pointer points to
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefReturnMemberArgument_SuspendingCall_ReportsCURI0062AtArgument()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/RefReturnMemberArgumentKernels.cu.cs");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 38, 25, 38, 51),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 39, 25, 39, 53),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 41, 28, 41, 45),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 52, 28, 52, 49),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 53, 28, 53, 51),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 54, 25, 54, 50),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 60, 28, 60, 53),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 61, 28, 61, 56)
            ],
            actual);
    }

    // The state machine frame holds values only, so a variable that a call, a property or an indexer selects by
    // reference cannot be kept while the value assigned to it splits: the CPU lowering would run the split first and
    // select the variable after it, where C# selects it first. Reported at the target, in the CUDA dialect for a call
    // that suspends, on the CPU dialects also for a warp shuffle
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefReturnTargetSplit_SuspendingValue_ReportsCURI0062AtTarget()
    {
        var actual = await RunReportedAsync("Analyzers/BarrierUsage/RefReturnTargetSplitKernels.cu.cs");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 80, 9, 80, 32),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 89, 9, 89, 37),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 98, 9, 98, 35),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 110, 9, 110, 23),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 111, 9, 111, 18),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 120, 9, 120, 37),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 190, 9, 190, 44),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 200, 9, 200, 54),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 209, 9, 209, 54),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 218, 9, 218, 40),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 227, 48, 227, 80),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 236, 50, 236, 67),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 245, 9, 245, 60),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 254, 9, 254, 43),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 263, 9, 263, 78),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 272, 9, 272, 62),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 281, 9, 281, 60),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 290, 9, 290, 48),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 299, 9, 299, 48),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 308, 9, 308, 52),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 318, 9, 318, 43),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 327, 9, 327, 48),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 338, 9, 338, 51),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 339, 9, 339, 46),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 340, 9, 340, 59),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 356, 9, 356, 37),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 375, 9, 375, 48),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 384, 9, 384, 58)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefReturnTargetSplit_WarpShuffleValue_ReportsCURI0062OnlyOnCpuDialect()
    {
        var cpu = await RunReportedAsync("Analyzers/BarrierUsage/RefReturnTargetSplitKernels.cu.cs", "Cpu");

        Assert.Contains((CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 129, 9, 129, 35), cpu);
        Assert.Equal(29, cpu.Count);

        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/RefReturnTargetSplitKernels.cu.cs", s_analyzer)
            .WithDialect("Cpu")
            .GetDiagnosticsAsync();
        Assert.All(
            diagnostics.Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id &&
                                          d.Location.GetLineSpan().StartLinePosition.Line == 128),
            static d => Assert.Contains(" cannot be called in a value assigned to a variable that a call or a property " +
                                        "selects by reference",
                d.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    // The condition and the indices of a ref conditional run after the split of the value: the target is reported only
    // when they could choose another variable then, run code of the user, or throw after the value has written memory
    // mutant: StaysInPlace returning false reports the statements of StaysInPlaceKernel
    // mutant: ValueWritesMemory without the case of a warp collective reports its element and compound targets
    // mutant: the receiver that memory holds taken as a variable drops the report of holders[i].Data[0]
    // mutant: IsPlainSelection returning true drops the reports of the ref getter h.Next and the pattern i is 5; the
    // other getter, the conversion and the call stay reported by the later checks of StaysInPlace
    // mutant: TryAddMemberPath returning true at once drops the reports of the index outside the conditional
    // mutant: ValueWritesMemory without the ref argument check drops the report of MatchAllSync
    // mutant: IsPlainSelection without the null pattern check reports the null tests of PlainOperationsKernel
    // mutant: IsNullPattern returning true drops the report of the pattern i is 5
    // mutant: StaysInPlace without the check of two errors (or MayTrapOnElementsOnly returning true) drops the first five
    // reports of ReportedOrderKernel
    // mutant: MayTrapOnElementsOnly returning false reports the target a[i + 1] of StaysInPlaceKernel, whose value reads a[i]
    // mutant: IsElementAccess without the ulong check drops the report of log[wide]
    // mutant: StaysInPlace looking for the assignment at value.Parent reports every statement of WrappedValueKernel
    // survives: IsPlainSelection without the check of the operand of a null test, since the operands of the null tests
    // here are locals and parameters. A lifted user conversion as the operand, (bool?)e is null, is reported by this
    // check alone (the syntax effects miss its call, #2885), and joins ReportedOperationsKernel once that is fixed
    [Theory]
    [InlineData("Cpu", new[] { 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 147, 148, 149, 150, 151, 152, 153, 207, 208, 210, 211, 212, 213, 214, 215, 216 })]
    [InlineData("Cuda", new[] { 68, 69, 70, 71, 73, 108, 153, 207, 208, 210 })]
    [Scenario(TestScenario.Boundary)]
    public async Task RefConditionalTargetSplit_SelectionChangesAcrossSplit_ReportsOnlyThatTarget(string dialect,
        int[] lines)
    {
        var actual = await RunReportedAsync("Analyzers/BarrierUsage/RefConditionalTargetSplitKernels.cu.cs", dialect);

        Assert.Equal(lines, actual.Select(static d => d.StartLine));
    }

    // The variable that the user keeps in a ref local is CURI0039's, which is reported once; the check of the target
    // does not add CURI0062 for it
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefReturnTargetSplit_UserRefLocal_ReportsCURI0039Only()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/UserRefLocalTargetKernels.cu.cs", s_analyzer)
            .WithDialect("Cpu")
            .GetDiagnosticsAsync();

        Assert.DoesNotContain(diagnostics, static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id);
        Assert.Contains(diagnostics, static d => d.Id == CuriusDiagnostics.CrossBarrierRefStructProhibited.Id);
    }

    // A ref struct value that an earlier operand of the expression evaluates cannot be held by the frame while a later
    // operand splits; a local span is CURI0039's, a split before the span is made and a span read into a value before
    // the split are allowed
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefStructValueSplit_SuspendingOperandAfterSpan_ReportsCURI0062AtSpan()
    {
        var actual = await RunReportedAsync("Analyzers/BarrierUsage/RefStructValueSplitKernels.cu.cs");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 41, 17, 41, 31),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 50, 42, 50, 56),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 74, 42, 74, 56),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 85, 48, 85, 62),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 102, 70, 102, 82),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 111, 33, 111, 46)
            ],
            actual);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefStructValueSplit_WarpShuffleAfterSpan_ReportsCURI0062OnlyOnCpuDialect()
    {
        var cpu = await RunReportedAsync("Analyzers/BarrierUsage/RefStructValueSplitKernels.cu.cs", "Cpu");

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 32, 17, 32, 43),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 41, 17, 41, 31),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 50, 42, 50, 56),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 74, 42, 74, 56),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 85, 48, 85, 62),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 102, 70, 102, 82),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 111, 33, 111, 46)
            ],
            cpu);

        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/RefStructValueSplitKernels.cu.cs", s_analyzer)
            .WithDialect("Cpu")
            .GetDiagnosticsAsync();
        Assert.All(
            diagnostics.Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id &&
                                          d.Location.GetLineSpan().StartLinePosition.Line == 31),
            static d => Assert.Contains(" cannot be called after an earlier operand of the same expression evaluated " +
                                        "a ref struct value",
                d.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    // A span variable that CURI0039 reports and the span value that Slice returns on the same statement are two
    // different values; the value is reported once and the variable is not reported as CURI0062 as well
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task RefStructValueSplit_SpanVariableChain_ReportsEachValueOnce()
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer("Analyzers/BarrierUsage/RefStructValueSplitKernels.cu.cs", s_analyzer)
            .WithDialect("Cpu")
            .GetDiagnosticsAsync();

        var onChain = diagnostics.Where(static d => d.Location.GetLineSpan().StartLinePosition.Line == 110)
            .Select(static d => d.Id)
            .ToArray();
        Assert.Equal([CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id], onChain);
    }

    // A field of a value passed to an in parameter without the keyword is a copy, and ref this.F names a field of the
    // struct itself; neither is a by-reference argument that CURI0062 reports (#850 review)
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task ValueFieldOrOwnFieldArgument_SuspendingCall_DoesNotReportCURI0062()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/ValueFieldInArgumentKernels.cu.cs");

        Assert.DoesNotContain(actual, static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncYieldInKernel_AwaitOrYield_ReportsCURI0046()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/AsyncYieldInKernelKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0046");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task LockStatementInKernel_LockSyntax_ReportsCURI0047()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/LockStatementInKernelKernels.cu.cs", s_analyzer)
                               .ReportsErrorsAsync("CURI0047");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task UserDefinedGpuType_CustomTypeBarrierCall_IsNotTreatedAsBarrier()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/LookalikeGpuTypeKernels.cu.cs", s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UserDefinedGpuKernelAttribute_CustomAttribute_IsNotTreatedAsKernel()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/LookalikeGpuKernelAttributeKernels.cu.cs", s_analyzer)
                                                 .GetDiagnosticsAsync();

        // The barrier is reported as called from host code, not as divergent inside a kernel
        Assert.Contains(diagnostics, d => d.Id == "CURI0042");
        Assert.DoesNotContain(diagnostics, d => d.Id == "CURI0037");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ReconvergenceJump_GotoIntoMiddle_ReportsCURI0120OnGoto()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/ReconvergenceJumpKernels.cu.cs");

        Assert.Equal(
            [
                ("CURI0120", 25, 13, 25, 22),
                ("CURI0120", 39, 13, 39, 22),
                ("CURI0120", 64, 21, 64, 30),
                ("CURI0120", 101, 13, 101, 22),
                ("CURI0120", 113, 13, 113, 22),
                ("CURI0120", 139, 21, 139, 30),
                ("CURI0120", 168, 21, 168, 33),
                ("CURI0120", 196, 17, 196, 29),
                ("CURI0120", 213, 17, 213, 29),
                ("CURI0120", 215, 17, 215, 29),
                ("CURI0120", 232, 21, 232, 30),
                ("CURI0120", 270, 21, 270, 32),
                ("CURI0120", 299, 21, 299, 33)
            ],
            actual);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ReconvergenceJump_Generator_ReportsOnlyCURI0120WithoutInternalError(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/ReconvergenceJumpKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.Equal(
            [
                (DiagnosticOrigin.Analyzer, 25, 13, 25, 22),
                (DiagnosticOrigin.Analyzer, 39, 13, 39, 22),
                (DiagnosticOrigin.Analyzer, 64, 21, 64, 30),
                (DiagnosticOrigin.Analyzer, 101, 13, 101, 22),
                (DiagnosticOrigin.Analyzer, 113, 13, 113, 22),
                (DiagnosticOrigin.Analyzer, 139, 21, 139, 30),
                (DiagnosticOrigin.Analyzer, 168, 21, 168, 33),
                (DiagnosticOrigin.Analyzer, 196, 17, 196, 29),
                (DiagnosticOrigin.Analyzer, 213, 17, 213, 29),
                (DiagnosticOrigin.Analyzer, 215, 17, 215, 29),
                (DiagnosticOrigin.Analyzer, 232, 21, 232, 30),
                (DiagnosticOrigin.Analyzer, 270, 21, 270, 32),
                (DiagnosticOrigin.Analyzer, 299, 21, 299, 33)
            ],
            run.Analyzer
                .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
                .ToImmutableArray()
                .Ranges("CURI0120")
                .OrderBy(static r => r.StartLine)
                .ToList());
        Assert.Equal(13, run.Analyzer.Length);
        Assert.Empty(run.Generator);
        Assert.Empty(KernelDiagnostics.FindStatedFailures(run));
        var inputTrees = run.Input.SyntaxTrees.ToHashSet();
        Assert.All(
            run.Output.SyntaxTrees.Where(tree => !inputTrees.Contains(tree)),
            static tree => Assert.DoesNotContain(
                tree.GetRoot().DescendantTrivia(),
                static trivia => trivia.IsKind(SyntaxKind.ErrorDirectiveTrivia)));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task ReconvergenceJump_ToLoopHeadOrWithoutActiveMask_HasNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer("Analyzers/BarrierUsage/ReconvergenceJumpValidKernels.cu.cs", s_analyzer)
                               .ReportsNoDiagnosticsAsync();
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task ReconvergenceJumpValid_Generator_ReportsNoDiagnostics(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/ReconvergenceJumpValidKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        Assert.Empty(run.Analyzer);
        Assert.Empty(run.Generator);
        Assert.Empty(KernelDiagnostics.FindStatedFailures(run));
        var inputTrees = run.Input.SyntaxTrees.ToHashSet();
        Assert.All(
            run.Output.SyntaxTrees.Where(tree => !inputTrees.Contains(tree)),
            static tree => Assert.DoesNotContain(
                tree.GetRoot().DescendantTrivia(),
                static trivia => trivia.IsKind(SyntaxKind.ErrorDirectiveTrivia)));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ReconvergenceJump_NestedFunctionWithMiddleGoto_ReportsOnlyCURI0062WithoutCURI0120()
    {
        var actual = await RunAsync("Analyzers/BarrierUsage/ReconvergenceJumpNestedFunctionKernels.cu.cs", "Cpu");

        Assert.Equal(
            [
                ("CURI0062", 19, 17, 19, 34),
                ("CURI0062", 47, 17, 47, 34),
                ("CURI0062", 75, 17, 75, 34),
                ("CURI0062", 101, 30, 101, 47),
                ("CURI0062", 103, 40, 103, 57)
            ],
            actual);
        Assert.DoesNotContain(actual, static d => d.Id == "CURI0120");
        Assert.Empty(await RunAsync("Analyzers/BarrierUsage/ReconvergenceJumpNestedFunctionKernels.cu.cs", "Cuda"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ChainedLabelJump_GotoToInnerLabelFromAnotherState_ReportsCURI0121OnceFromTheGeneratorOnlyAndTheOutputCompiles()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/ChainedLabelGotoKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");

        var id = CuriusDiagnostics.GotoToChainedLabelAcrossStates.Id;
        // An IDE shows the diagnostics of the analyzer and of the generator side by side and merges none, so a goto
        // reported from both places is seen twice (#2121): the generator alone reports it, once per goto
        // mutant: KernelBarrierValidator calling a Validate of CURI0121 again -> the analyzer reports every goto too
        // mutant: FindGotosToChainedLabelsAcrossStates `!=` -> `==` -> none of these, and the same-state goto instead
        // mutant: the chain walk stops after one inner label -> no report at line 59
        // mutant: NumberStates with an empty set of state labels -> no report at line 85
        // mutant: HeldRefLocalSite.Collect without the CURI0121 sites -> the generator reports nothing
        Assert.Empty(run.Analyzer.Where(d => d.Id == id));
        Assert.Equal(
            [
                (DiagnosticOrigin.Generator, 21, 13, 21, 25),
                (DiagnosticOrigin.Generator, 35, 13, 35, 25),
                (DiagnosticOrigin.Generator, 59, 13, 59, 24),
                (DiagnosticOrigin.Generator, 85, 13, 85, 25),
                (DiagnosticOrigin.Generator, 102, 13, 102, 25)
            ],
            GeneratorRanges(run, id));
        Assert.Equal(5, run.Generator.Length);
        Assert.Empty(KernelDiagnostics.FindStatedFailures(run));
        // The managed output of a rejected method is not written: no CS0159 is generated
        // mutant: ManagedCSharpTranspiler.CreateBody without the GotosToChainedLabelsAcrossStates branch -> CS0159
        Assert.Empty(run.Output.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => d.ToString()));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task ChainedLabelJump_CudaDialectExported_ReportsTheDeviceFunctionOnly()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/ChainedLabelGotoKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cuda");

        // A CUDA project exports its device code by default: its consumers on the CPU paths run the managed state
        // machine of the device function, which the rejected jump leaves empty. The kernels run on the GPU as written
        // mutant: ReportHeldRefLocals with the kernels' sites on CUDA -> the generator reports the kernels too
        var id = CuriusDiagnostics.GotoToChainedLabelAcrossStates.Id;
        Assert.Empty(run.Analyzer.Where(d => d.Id == id));
        Assert.Equal([(DiagnosticOrigin.Generator, 102, 13, 102, 25)], GeneratorRanges(run, id));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task ChainedLabelJump_GotoAcrossBarrier_ReportsCURI0040FromTheAnalyzerOnlyAndCURI0121FromTheGeneratorOnly()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/ChainedLabelGotoBarrierKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");

        // A goto across a barrier or a call that suspends gets CURI0040 only; one across a shuffle alone keeps CURI0121,
        // though the method has a barrier before the chain. CURI0040 comes from the analyzer alone and CURI0121 from the
        // generator alone: an IDE merges none, so a goto reported from both places is seen twice (#2390)
        // mutant: FindReported returning the gotos across a barrier, HeldRefLocalSite.Report giving them CURI0040 -> the
        // generator reports CURI0040 at lines 31 and 50 too
        // mutant: FindReported without the IsCrossBarrierGoto check -> CURI0121 at lines 31 and 50 too
        // mutant: IsCrossBarrierGoto given the goto of the lowered body -> CURI0121 at lines 31 and 50 too
        // mutant: HeldRefLocalSite.Collect skipping a method that has a barrier -> no CURI0121 at line 70
        var curi0040 = CuriusDiagnostics.CrossBarrierGotoProhibited.Id;
        var curi0121 = CuriusDiagnostics.GotoToChainedLabelAcrossStates.Id;
        var analyzer = run.Analyzer
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .ToImmutableArray();
        Assert.Equal(
            [(DiagnosticOrigin.Analyzer, 31, 13, 31, 25), (DiagnosticOrigin.Analyzer, 50, 13, 50, 25)],
            analyzer.Ranges(curi0040).OrderBy(static r => r.StartLine).ToList());
        Assert.Empty(analyzer.Ranges(curi0121));
        Assert.Equal([(DiagnosticOrigin.Generator, 70, 13, 70, 25)], GeneratorRanges(run, curi0121));
        Assert.DoesNotContain(run.Generator, d => d.Id == curi0040);
        Assert.Single(run.Generator);
    }

    [Theory]
    [InlineData("ChainedBarrierBackInnerKernel", 31)]
    [InlineData("ChainedSuspendingCallBackInnerKernel", 50)]
    [Scenario(TestScenario.SadPath)]
    public void ChainedLabelJump_GotoAcrossBarrierWithoutAnalyzers_ManagedBodyThrowsAtTheJumpAndTheLauncherEnds(
        string kernelName, int line)
    {
        // A caller in the compilation: the launcher takes a span, which reflection cannot pass
        var caller = CSharpSyntaxTree.ParseText($$"""
            namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

            public static class ChainedLabelGotoBarrierCaller
            {
                public static void Run(int[] result) =>
                    ChainedLabelGotoBarrierKernels.Launch{{kernelName}}(result, blockDimX: 4);
            }
            """, new CSharpParseOptions(LanguageVersion.Preview));
        var unnamed = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/ChainedLabelGotoBarrierKernels.cu.cs"));
        // The place of the goto in the message is the file name and the position, so the tree needs a path
        var kernelTree = unnamed.SyntaxTrees[0];
        var compilation = unnamed
            .ReplaceSyntaxTree(kernelTree, CSharpSyntaxTree.ParseText(kernelTree.GetText(),
                new CSharpParseOptions(LanguageVersion.Preview), "ChainedLabelGotoBarrierKernels.cu.cs"))
            .AddSyntaxTrees(caller);
        var driver = CSharpGeneratorDriver.Create(
            generators: [new GpuKernelGenerator().AsSourceGenerator()],
            additionalTexts: null,
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            optionsProvider: new TestAnalyzerConfigOptionsProvider("Cpu"));
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        using var peStream = new MemoryStream();
        Assert.True(output.Emit(peStream).Success);
        peStream.Position = 0;
        var loadContext = new AssemblyLoadContext($"ChainedLabelJumpThrow_{Guid.NewGuid():N}", isCollectible: true);
        var launcher = loadContext.LoadFromStream(peStream)
            .GetType("Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage.ChainedLabelGotoBarrierCaller",
                throwOnError: true)
            ?.GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(launcher);

        // The analyzers are not run, so CURI0040 does not stop the build, and an empty body would leave the state
        // machine without ending (the launcher loops for ever): the body throws at the goto instead
        // mutant: ManagedCSharpTranspiler.CreateBody returning an empty body again -> the launcher does not end
        var launch = Task.Run(() =>
        {
            using (GpuExecution.Use(KernelExecution.Managed))
            {
                launcher.Invoke(null, [new int[4]]);
            }
        });
        var ended = false;
        try
        {
            ended = launch.Wait(TimeSpan.FromSeconds(30));
        }
        catch (AggregateException)
        {
            ended = true;
        }

        Assert.True(ended, "the managed launcher did not end");
        var failure = Assert.IsType<AggregateException>(launch.Exception).Flatten().InnerException;
        var thrown = Assert.IsType<NotSupportedException>(
            failure is TargetInvocationException invocation ? invocation.InnerException : failure);
        Assert.Contains(CuriusDiagnostics.CrossBarrierGotoProhibited.Id, thrown.Message, StringComparison.Ordinal);
        Assert.Contains($"ChainedLabelGotoBarrierKernels.cu.cs({line},13)", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("goto second", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task ChainedLabelJump_CudaDialectNotExported_ReportsNothing()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/ChainedLabelGotoKernels.cu.cs"));

        // Without the export no managed state machine is emitted, so the CUDA jump is left as written
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cuda",
            new Dictionary<string, string> { ["build_property.CuriusExportDeviceCode"] = "false" });

        Assert.DoesNotContain(run.Analyzer, static d => d.Id == CuriusDiagnostics.GotoToChainedLabelAcrossStates.Id);
        // mutant: ReportHeldRefLocals without the early return for CUDA without the export -> the device function's CURI0121
        Assert.Empty(run.Generator);
        Assert.Empty(KernelDiagnostics.FindStatedFailures(run));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task ChainedLabelJumpValid_Generator_ReportsNoDiagnostics(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/ChainedLabelGotoValidKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        // Same state, first label, a label with a statement of its own, and an unroll hint before chained labels: no
        // CURI0121, and no CURI0017 stated as #error in the CPU C++ output (which splitting the chain would give)
        // mutant: FindGotosToChainedLabelsAcrossStates without the state comparison -> CURI0121 on the same-state goto
        Assert.Empty(run.Analyzer);
        Assert.Empty(run.Generator);
        Assert.Empty(KernelDiagnostics.FindStatedFailures(run));
        Assert.Empty(run.Output.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => d.ToString()));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task SameNameLabels_GotoToTheLabelOfItsOwnBlock_JudgedByThatLabel()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/SameNameLabelGotoKernels.cu.cs"));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");

        // Sibling blocks may declare one label name. A goto is measured against the label C# binds it to, so a barrier
        // between the blocks is crossed by neither goto; one inside the goto's own block still is (CURI0040), and a
        // chained goto across a shuffle alone stays CURI0121, from the generator
        // mutant: CrossBarrierChecks.FindTargetLabel by name -> CURI0040 at lines 31, 91 and 114 too
        // mutant: the nearest label of the name before the goto -> CURI0040 at line 114 (the forward goto)
        // mutant: FindReported finding the label by name -> no CURI0121 at line 91, the generator reports CURI0040 there
        var curi0040 = CuriusDiagnostics.CrossBarrierGotoProhibited.Id;
        var curi0121 = CuriusDiagnostics.GotoToChainedLabelAcrossStates.Id;
        var analyzer = run.Analyzer
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .ToImmutableArray();
        Assert.Equal([(DiagnosticOrigin.Analyzer, 59, 17, 59, 28)], analyzer.Ranges(curi0040).ToList());
        Assert.Empty(analyzer.Ranges(curi0121));
        Assert.Equal([(DiagnosticOrigin.Generator, 91, 17, 91, 29)], GeneratorRanges(run, curi0121));
        Assert.Single(run.Generator);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SuspendingCallContext_LambdaAndLocalFunction_ReportsCURI0062OnlyThere(string dialect)
    {
        const string testCase = "Analyzers/BarrierUsage/SuspendingCallContextKernels.cu.cs";
        var actual = await RunAsync(testCase, dialect);

        Assert.Equal(
            [
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 23, 26, 23, 33),
                (CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id, 31, 21, 31, 28)
            ],
            actual);

        var messages = (await GeneratorTestRunner
                .TestAnalyzer(testCase, s_analyzer)
                .WithDialect(dialect)
                .GetDiagnosticsAsync())
            .OrderBy(static d => d.Location.SourceSpan.Start)
            .Select(static d => d.GetMessage(CultureInfo.InvariantCulture))
            .ToArray();
        Assert.Contains("in a lambda or anonymous method", messages[0], StringComparison.Ordinal);
        Assert.Contains("in a local function", messages[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StructMemberAndCollectionBuilder_InDivergentBranchOrWithVariantArg_MatchesDirectCallDiagnostics(
        string dialect)
    {
        const string testCase = "Analyzers/BarrierUsage/StructMemberBarrierKernels.cu.cs";
        var actual = await RunAsync(testCase, dialect);
        var curi0039 = CuriusDiagnostics.CrossBarrierRefStructProhibited.Id;
        var curi0043 = CuriusDiagnostics.FixedBlockBarrierProhibited.Id;
        var curi0083 = CuriusDiagnostics.LaunchDependentDivergentBarrier.Id;
        var curi0084 = CuriusDiagnostics.BarrierAfterDivergentExit.Id;

        Assert.Equal(
            [
                (curi0084, 31, 13, 31, 31),
                (curi0084, 41, 13, 41, 31),
                (curi0084, 53, 13, 53, 31),
                (curi0084, 64, 13, 64, 31),
                (curi0084, 90, 13, 90, 31),
                (curi0084, 102, 13, 102, 31),
                (curi0084, 113, 13, 113, 31),
                (curi0084, 125, 13, 125, 31),
                (curi0084, 136, 13, 136, 31),
                (curi0083, 158, 17, 158, 58),
                (curi0083, 168, 36, 168, 42),
                (curi0084, 190, 13, 190, 31),
                (curi0083, 203, 13, 203, 59),
                (curi0083, 226, 13, 229, 14),
                (curi0043, 242, 25, 242, 32),
                (curi0083, 242, 25, 242, 32),
                (curi0083, 259, 21, 259, 27),
                (curi0084, 272, 13, 272, 31),
                (curi0084, 302, 13, 302, 31),
                (curi0083, 318, 11, 318, 20),
                (curi0084, 327, 9, 327, 18),
                (curi0084, 335, 17, 335, 59),
                (curi0083, 378, 52, 378, 56),
                (curi0083, 389, 13, 389, 19),
                (curi0084, 401, 13, 401, 31),
                (curi0083, 414, 9, 414, 15),
                (curi0083, 424, 9, 424, 15),
                (curi0083, 434, 9, 434, 13),
                (curi0083, 456, 13, 459, 14),
                (curi0039, 478, 19, 478, 20),
                (curi0039, 517, 19, 517, 20),
                (curi0083, 528, 9, 528, 39),
                (curi0084, 559, 13, 559, 31),
                (curi0084, 570, 13, 570, 31),
                (curi0084, 581, 13, 581, 31),
                (curi0084, 592, 13, 592, 31),
                (curi0084, 603, 13, 603, 31),
                (curi0084, 614, 13, 614, 31),
                (curi0084, 627, 13, 627, 31),
                (curi0084, 638, 13, 638, 31),
                (curi0083, 650, 17, 650, 56),
                (curi0083, 659, 17, 659, 57),
                (curi0083, 675, 17, 675, 55),
                (curi0083, 696, 13, 696, 30),
                (curi0083, 721, 17, 721, 53),
                (curi0083, 730, 17, 730, 54),
                (curi0084, 749, 13, 749, 31),
                (curi0084, 771, 13, 771, 31),
                (curi0084, 793, 13, 793, 31),
                (curi0083, 896, 16, 896, 62)
            ],
            actual);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task PartialPolymorphicRecursion_AnalyzerAndGenerator_ReportCURI0123WithoutOverflow(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            namespace PartialPolyAnalyzerCases;

            public struct PolyWrap<T>
            {
                public T Value;
            }

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                public static partial void PartialPolyNonExtAttrDef<T>(int depth, T value);

                public static partial void PartialPolyNonExtAttrDef<T>(int depth, T value)
                {
                    if (depth <= 0)
                    {
                        return;
                    }

                    PartialPolyNonExtAttrDef<PolyWrap<T>>(depth - 1, new PolyWrap<T> { Value = value });
                }

                [GpuKernel]
                public static void PartialPolyNonExtAttrDefKernel(int[] data)
                {
                    PartialPolyNonExtAttrDef(2, 0);
                    Gpu.SyncThreads();
                    data[0] = 1;
                }

                public static partial void PartialPolyNonExtAttrImpl<T>(int depth, T value);

                [GpuDeviceFunction]
                public static partial void PartialPolyNonExtAttrImpl<T>(int depth, T value)
                {
                    if (depth <= 0)
                    {
                        return;
                    }

                    PartialPolyNonExtAttrImpl<PolyWrap<T>>(depth - 1, new PolyWrap<T> { Value = value });
                }

                [GpuKernel]
                public static void PartialPolyNonExtAttrImplKernel(int[] data)
                {
                    PartialPolyNonExtAttrImpl(2, 0);
                    Gpu.SyncThreads();
                    data[0] = 1;
                }

                [GpuDeviceFunction]
                public static partial int PartialPolyExtAttrDef<T>(this int depth, T value);

                public static partial int PartialPolyExtAttrDef<T>(this int depth, T value) =>
                    depth <= 0 ? 0 : (depth - 1).PartialPolyExtAttrDef(new PolyWrap<T> { Value = value });

                [GpuKernel]
                public static void PartialPolyExtAttrDefKernel(int[] data)
                {
                    data[0] = 2.PartialPolyExtAttrDef(0);
                    Gpu.SyncThreads();
                }

                public static partial int PartialPolyExtAttrImpl<T>(this int depth, T value);

                [GpuDeviceFunction]
                public static partial int PartialPolyExtAttrImpl<T>(this int depth, T value) =>
                    depth <= 0 ? 0 : (depth - 1).PartialPolyExtAttrImpl(new PolyWrap<T> { Value = value });

                [GpuKernel]
                public static void PartialPolyExtAttrImplKernel(int[] data)
                {
                    data[0] = 2.PartialPolyExtAttrImpl(0);
                    Gpu.SyncThreads();
                }

                [GpuDeviceFunction]
                public static partial void PartialPolyIndirectAttrDef<T>(int depth, T value);

                public static partial void PartialPolyIndirectAttrDef<T>(int depth, T value)
                {
                    if (depth <= 0)
                    {
                        return;
                    }

                    PartialPolyIndirectHelperDef(depth, value);
                }

                [GpuDeviceFunction]
                public static void PartialPolyIndirectHelperDef<U>(int depth, U value) =>
                    PartialPolyIndirectAttrDef(depth - 1, new PolyWrap<U> { Value = value });

                [GpuKernel]
                public static void PartialPolyIndirectAttrDefKernel(int[] data)
                {
                    PartialPolyIndirectAttrDef(2, 0);
                    Gpu.SyncThreads();
                    data[0] = 1;
                }

                public static partial void PartialPolyIndirectAttrImpl<T>(int depth, T value);

                [GpuDeviceFunction]
                public static partial void PartialPolyIndirectAttrImpl<T>(int depth, T value)
                {
                    if (depth <= 0)
                    {
                        return;
                    }

                    PartialPolyIndirectHelperImpl(depth, value);
                }

                [GpuDeviceFunction]
                public static void PartialPolyIndirectHelperImpl<U>(int depth, U value) =>
                    PartialPolyIndirectAttrImpl(depth - 1, new PolyWrap<U> { Value = value });

                [GpuKernel]
                public static void PartialPolyIndirectAttrImplKernel(int[] data)
                {
                    PartialPolyIndirectAttrImpl(2, 0);
                    Gpu.SyncThreads();
                    data[0] = 1;
                }
            }
            """;

        var compilation = RoslynTestUtility.CreateCompilation(Source);
        Assert.Empty(compilation.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => d.ToString()));
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);
        var curi0123 = CuriusDiagnostics.GenericDeviceFunctionNotCompiled.Id;
        var stated = KernelDiagnostics.FindStatedFailures(run);

        Assert.Equal(8, run.Analyzer.Count(d => d.Id == curi0123));
        Assert.Empty(run.Generator);
        Assert.Equal(8, stated.Count);
        Assert.All(stated, static f => Assert.True(f.IsReported, f.Failure));
    }

    [Theory]
    [InlineData("Cpu", "", "", 4)]
    [InlineData("Cpu", "build_property.CuriusNativeBarrierModel", "Stack", 4)]
    [InlineData("Cpu", "build_property.CuriusManagedBarrierModel", "Stack", 4)]
    [InlineData("Cuda", "", "", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task ReselectedReceiverStructCallWithWarpShuffle_CpuPaths_ReportsCuri0062AndAllowsCuda(
        string dialect,
        string optionKey,
        string optionValue,
        int expectedCount)
    {
        const string Source = """
            using System;
            using Kassyi.Curius.Core;

            namespace ReselectedReceiverWarpShuffle;

            public partial struct Counter
            {
                public int X;

                [GpuDeviceFunction]
                public int AddGet(int v)
                {
                    X += v;
                    return X;
                }
            }

            public struct Holder
            {
                public Counter[] Items;

                public ref Counter RefProp => ref Items[0];
            }

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                private static ref Counter RefTo(ref Counter s, ref int log)
                {
                    log = 42;
                    return ref s;
                }

                [GpuDeviceFunction]
                private static Span<Counter> GetSpan(Counter[] items) => items;

                [GpuKernel]
                public static void CallSites(Counter[] items, int[] r, bool flag)
                {
                    int t = ThreadIndex.X;
                    var s = new Counter { X = 10 };
                    int log = 0;
                    int a0 = RefTo(ref s, ref log).AddGet(Warp.ShuffleSync(0xFu, log, 0));

                    var holder = new Holder { Items = items };
                    int a1 = holder.RefProp.AddGet(Warp.ShuffleSync(0xFu, log, 0));

                    var c1 = new Counter { X = 1 };
                    var c2 = new Counter { X = 2 };
                    int a2 = (flag ? ref c1 : ref c2).AddGet(Warp.ShuffleSync(0xFu, log, 0));

                    int a3 = GetSpan(items)[0].AddGet(Warp.ShuffleSync(0xFu, log, 0));
                    r[t] = a0 + a1 + a2 + a3;
                }
            }
            """;

        var compilation = RoslynTestUtility.CreateCompilation(Source);
        Dictionary<string, string>? options = string.IsNullOrEmpty(optionKey) || string.IsNullOrEmpty(optionValue)
            ? null
            : new Dictionary<string, string> { [optionKey] = optionValue };
        var diagnostics = await compilation
            .WithAnalyzers([s_analyzer], new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider(dialect, options)))
            .GetAnalyzerDiagnosticsAsync();

        var curi0062 = diagnostics.Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id).ToArray();
        Assert.Equal(expectedCount, curi0062.Length);
        if (expectedCount == 0)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.All(curi0062, static d => Assert.Contains(
                "receiver is selected by a call, a property or a ref conditional",
                d.GetMessage(CultureInfo.InvariantCulture),
                StringComparison.Ordinal));
        }
    }

    // A kernel that both CPU paths run on stacks keeps the reference and the span on the thread's stack, so only the
    // device function, which a kernel that falls back may run as a state machine, is reported then. An unset switch of
    // one path lets that path move the kernel to stacks too; the compilation has no native stacks unless asked for
    // mutant: reporting without the eligibility of the kernel keeps 4 reports with both models set to Stack
    [Theory]
    [InlineData("", "", 4)]
    [InlineData("Stack", "", 2)]
    [InlineData("Stack", "StateMachine", 4)]
    [InlineData("", "Stack", 4)]
    [InlineData("Stack", "Stack", 2)]
    [Scenario(TestScenario.Boundary)]
    public async Task FrameUnholdableSplit_KernelOnStacksOfBothCpuPaths_ReportsOnlyTheDeviceFunction(
        string nativeModel,
        string managedModel,
        int expectedCount)
    {
        const string Source = """
            using System;
            using Kassyi.Curius.Core;

            namespace FrameUnholdableStackOnly;

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                private static ref int Slot(int[] cells, int i) => ref cells[i];

                [GpuDeviceFunction]
                private static int Suspender(int[] data)
                {
                    Gpu.SyncThreads();
                    return data[0];
                }

                [GpuDeviceFunction]
                private static int Consume(Span<int> span, int value) => span[0] + value;

                [GpuDeviceFunction]
                private static int Step(int[] cells, int[] data, int t)
                {
                    Slot(cells, t) = Suspender(data);
                    return Consume(cells.AsSpan(1), Suspender(data));
                }

                [GpuKernel]
                public static void Assign(int[] cells, int[] data)
                {
                    int t = ThreadIndex.X;
                    Slot(cells, t) = Suspender(data);
                    data[t] = Consume(cells.AsSpan(1), Suspender(data));
                    data[t + 1] = Step(cells, data, t);
                }
            }
            """;

        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var options = new Dictionary<string, string>();
        if (nativeModel.Length > 0)
        {
            options["build_property.CuriusNativeBarrierModel"] = nativeModel;
        }

        if (managedModel.Length > 0)
        {
            options["build_property.CuriusManagedBarrierModel"] = managedModel;
        }

        var diagnostics = await compilation
            .WithAnalyzers([s_analyzer], new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider("Cpu", options)))
            .GetAnalyzerDiagnosticsAsync();

        var curi0062 = diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id)
            .ToArray();
        Assert.Equal(expectedCount, curi0062.Length);
        // The device function Step comes before the kernel, so its reports are on the lines above it
        var kernelLine = Array.FindIndex(Source.Split('\n'),
            static line => line.Contains("void Assign", StringComparison.Ordinal));
        Assert.Equal(2, curi0062.Count(d => d.Location.GetLineSpan().StartLinePosition.Line < kernelLine));
    }

    // A kernel that reaches Warp.ActiveMask() runs the structured passes on stacks: the IR keeps a reference that a call
    // returns, but leaves a ref conditional target to the syntax passes, which would make the shuffle (and Flip, which
    // changes the flag) run before the conditional selects the array, so only the kernel with the mask is reported
    // mutant: exempting every stack-only kernel, without asking whether the IR wrote the statement, reports nothing
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [Scenario(TestScenario.SadPath)]
    public async Task FrameUnholdableSplit_RefConditionalTargetInAStackKernelWithTheMask_IsReported(bool readsMask,
        int expectedCount)
    {
        var mask = readsMask ? "if (Warp.ActiveMask() == 0u) { return; }" : "";
        var source = $$"""
            using Kassyi.Curius.Core;

            namespace FrameUnholdableStackMask;

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                private static int Flip(ref bool flag)
                {
                    flag = !flag;
                    return 1;
                }

                [GpuDeviceFunction]
                private static ref int Slot(int[] cells, int i) => ref cells[i];

                [GpuKernel]
                public static void Pick(int[] a, int[] b)
                {
                    {{mask}}
                    int t = ThreadIndex.X;
                    bool flag = true;
                    (flag ? ref a[t] : ref b[t]) = Warp.ShuffleSync(0xFFFFFFFFu, Flip(ref flag), 0);
                    Slot(a, t) = Warp.ShuffleSync(0xFFFFFFFFu, t, 0);
                }
            }
            """;

        var compilation = RoslynTestUtility.CreateCompilation(source);
        var options = new Dictionary<string, string>
        {
            ["build_property.CuriusNativeBarrierModel"] = "Stack",
            ["build_property.CuriusManagedBarrierModel"] = "Stack"
        };

        var diagnostics = await compilation
            .WithAnalyzers([s_analyzer], new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider("Cpu", options)))
            .GetAnalyzerDiagnosticsAsync();

        var curi0062 = diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id)
            .ToArray();
        Assert.Equal(expectedCount, curi0062.Length);
        Assert.All(curi0062, static d =>
            Assert.StartsWith("(flag ?", d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan),
                StringComparison.Ordinal));
    }

    // The both-stacks build compiles the stack differential kernels with this analyzer, the twins that read the mask
    // included, whose statements the IR writes out
    // mutant: asking only for the mask, without the statements the IR wrote, reports the twins
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task FrameUnholdableSplit_StackDifferentialKernelsOnBothStacks_ReportOnlyTheListedKernels()
    {
        var path = StackDifferentialKernelsPath();
        var compilation = RoslynTestUtility.CreateCompilationAt(path, await File.ReadAllTextAsync(path),
            ["CURIUS_CPU", "CURIUS_BOTH_STACKS"]);
        var options = new Dictionary<string, string>
        {
            ["build_property.CuriusNativeBarrierModel"] = "Stack",
            ["build_property.CuriusManagedBarrierModel"] = "Stack"
        };

        var diagnostics = await compilation
            .WithAnalyzers([s_analyzer], new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider("Cpu", options)))
            .GetAnalyzerDiagnosticsAsync();

        // The by-reference argument of a call that splits (AddAfterBarrier(ref GetHolder(...).X, ...)) is a report of
        // its own, made for every model, which these kernels have kept since before the assignment and span forms
        Assert.Contains("RefCallTargetWithMaskKernel", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
        var reported = diagnostics
            .Where(static d =>
                d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id &&
                (d.GetMessage(CultureInfo.InvariantCulture).Contains(
                     FrameUnholdableSplitContexts.RefReturnTargetContext, StringComparison.Ordinal) ||
                 d.GetMessage(CultureInfo.InvariantCulture).Contains(
                     FrameUnholdableSplitContexts.RefStructValueContext, StringComparison.Ordinal)))
            .Select(static d => d.Location.SourceTree?.GetRoot().FindNode(d.Location.SourceSpan)
                .FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.ValueText)
            .Distinct()
            .Order(StringComparer.Ordinal);
        Assert.Equal(s_stackKernelsReportedWithTheMask, reported);
    }

    // The kernels of the file that read the mask and whose value is a split on a branch, whose target is a setter or
    // whose value is a user-defined &&: their order is kept and tested, and CURI0062 still names them
    private static readonly string[] s_stackKernelsReportedWithTheMask =
    [
        "NullForgivingRefCallSetterTargetWithMaskKernel",
        "RefCallAndValueWithMaskKernel",
        "RefCallConditionalValueWithMaskKernel",
        "RefCallElseValueWithMaskKernel",
        "RefCallOrValueWithMaskKernel",
        "RefCallSetterTargetWithMaskKernel",
        "RefCallUserDefinedAndTargetWithMaskKernel",
        "SpanSetterTargetWithMaskKernel"
    ];

    // An expression-bodied kernel that reaches Warp.ActiveMask() is one statement of its stack body, which the split
    // pass of the IR records by the span of its arrow clause: a target that a call returns is written out and accepted,
    // a ref conditional target is left to the syntax passes and stays reported
    // mutant: asking only for an enclosing statement reports the arrow body that the IR wrote out
    [Theory]
    [InlineData("Slot(a, ThreadIndex.X) = Warp.ShuffleSync(Warp.ActiveMask(), ThreadIndex.X, 0)", 0)]
    [InlineData("(IsFirst(a) ? ref a[0] : ref b[0]) = Warp.ShuffleSync(Warp.ActiveMask(), ThreadIndex.X, 0)", 1)]
    [Scenario(TestScenario.SadPath)]
    public async Task FrameUnholdableSplit_ExpressionBodiedStackKernelWithTheMask_IsReportedWhereTheIrLeavesIt(
        string body, int expectedCount)
    {
        var source = $$"""
            using Kassyi.Curius.Core;

            namespace FrameUnholdableArrowMask;

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                private static bool IsFirst(int[] cells) => cells[0] == 0;

                [GpuDeviceFunction]
                private static ref int Slot(int[] cells, int i) => ref cells[i];

                [GpuKernel]
                public static void Pick(int[] a, int[] b) => {{body}};
            }
            """;

        var curi0062 = await GetCuri0062OnBothStacksAsync(source);

        Assert.Equal(expectedCount, curi0062.Length);
    }

    // The structured passes bind the target of a deconstruction before a split in its value, so it is accepted; a split
    // on one branch of an operator is moved in front of the statement before the target is bound, so it stays reported
    // mutant: exempting every deconstruction whose targets are bound reports none of the conditional values
    [Theory]
    [InlineData("Suspender(a)", 0)]
    [InlineData("(a[0] > 0 ? 1 : 2) + Suspender(a)", 0)]
    [InlineData("Suspender(a) > 0 ? 1 : 2", 0)]
    [InlineData("a[0] > 0 ? Suspender(a) : 0", 1)]
    [InlineData("a[0] > 0 ? 0 : Suspender(a)", 1)]
    [InlineData("(a[0] > 0 && Suspender(a) > 0) ? 1 : 2", 1)]
    [InlineData("(a[0] > 0 || Suspender(a) > 0) ? 1 : 2", 1)]
    [Scenario(TestScenario.SadPath)]
    public async Task FrameUnholdableSplit_DeconstructionInAStackKernelWithTheMask_IsReportedForAConditionalSplit(
        string value, int expectedCount)
    {
        var source = RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/StackDeconstructionValueKernels.cu.cs")
            .Replace("= (Suspender(a), 1);", "= (" + value + ", 1);", StringComparison.Ordinal);

        var curi0062 = await GetCuri0062OnBothStacksAsync(source);

        Assert.Equal(expectedCount, curi0062.Length);
    }

    // The state machine reports a target that is selected by a reference when a split stands in the value. A split in
    // an index after the selection or in a later target is not reported, and neither is an element of a span variable:
    // what each of them gives on every path is tested in SplitAssignmentOrderDifferentialTests
    // mutant: looking for the split in the targets too reports the rows with a split in a later target
    [Theory]
    [InlineData("(Slot(b, t), x) = (Suspender(a), 1);", 1)]
    [InlineData("CellOf(cells, t).N ??= Suspender(a);", 1)]
    [InlineData("TruthOf(truths, t) = Left() && Right(a);", 1)]
    [InlineData("(Slot(b, t), b[x = 1]) = (1, Warp.ShuffleSync(0xFu, 5, 0));", 1)]
    [InlineData("(CellOf(cells, t).Prop, a[Suspender(a)]) = (1, 2);", 0)]
    [InlineData("(Slot(a, t++), b[Warp.ShuffleSync(0xFu, t, 0)]) = (3, 1);", 0)]
    [InlineData("(Slot(a, t++), b[b[t] - 200 + Warp.ShuffleSync(0xFu, 0, 0)]) = (3, 1);", 0)]
    [InlineData("(Slot(a, x), b[Warp.ShuffleSync(0xFu, x++, 0)]) = (3, 1);", 0)]
    [InlineData("(Slot(a, t), b[x++], b[Warp.ShuffleSync(0xFu, x, 0)]) = (1, 2, 3);", 0)]
    [InlineData("(Slot(a, b[0]), b[Suspender(b)]) = (1, 2);", 0)]
    [InlineData("(Slot(a, b[t]), b[t + Store(b, t)]) = (1, 2);", 0)]
    [InlineData("(Clamped(a, t), b[Warp.ShuffleSync(0xFu, t, 0)]) = (1, 2);", 0)]
    [InlineData("(Slot(a, t), b[c ? Warp.ShuffleSync(0xFu, 0, 0) : 0]) = (1, 2);", 0)]
    [InlineData("(Slot(a, t++), b[t + Warp.ShuffleSync(0xFu, (b = a)[t], 0)]) = (3, 5);", 0)]
    [InlineData("(Slot(a, t++), b[Warp.ShuffleSync(0xFu, (b = a)[t], 0) + t]) = (3, 5);", 0)]
    [InlineData("(Slot(a, t), b[Warp.ShuffleSync(0xFu, (b = a)[0], 0)]) = (3, 5);", 0)]
    [InlineData("(Slot(a, t), b![Warp.ShuffleSync(0xFu, (b = a)[0], 0)]!) = (3, 5);", 0)]
    [InlineData("(Slot(a, t), grid[x, Warp.ShuffleSync(0xFu, x++, 0)]) = (3, 1);", 0)]
    [InlineData("(Slot(a, t++), b[t + (Warp.ShuffleSync(0xFu, 0, 0) + (t = 0))]) = (3, 1);", 0)]
    [InlineData("(Slot(a, t++), b[t + Warp.ShuffleSync(0xFu, (t += 32) * 0, 0)]) = (3, 5);", 0)]
    [InlineData("(Slot(a, x), b[t + Warp.ShuffleSync(0xFu, (t += 32) * 0, 0)]) = (3, 5);", 0)]
    [InlineData("(Slot(a, t++)!, b[Warp.ShuffleSync(0xFu, t, 0)]!) = (3, 1);", 0)]
    [InlineData("(CellOf(cells, t).Buffer[Suspender(a)], x) = (1, 2);", 0)]
    [InlineData("CellOf(cells, t).Buffer[Suspender(a)] = 1;", 0)]
    [InlineData("(Slot(b, t), a[Suspender(a)]) = (1, 2);", 0)]
    [InlineData("((Slot(b, t), x), a[Suspender(a)]) = ((1, 2), 3);", 0)]
    [InlineData("(Slot(a, t++), b[t + Warp.ShuffleSync(0xFu, 0, 0)]) = (3, 1);", 0)]
    [InlineData("(CellOf(cells, t++).X, b[t + Suspender(b)]) = (3, 1);", 0)]
    [InlineData("(Slot(a, t), grid[x, Warp.ShuffleSync(0xFu, 0, 0)]) = (3, 1);", 0)]
    [InlineData("((Slot(a, t++))!, b![(t + Warp.ShuffleSync(0xFu, 0, 0))!]!) = (3, 1);", 0)]
    [InlineData("(a[Suspender(a)], Slot(b, t)) = (1, 2);", 0)]
    [InlineData("(Slot(b, Suspender(a)), x) = (1, 2);", 0)]
    [InlineData("(Slot(b, t), x) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[t + Store(b, t)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[Warp.ShuffleSync(0xFu, b[t] = 0, 0)]) = (1, 2);", 0)]
    [InlineData("(ChosenInABlock(a, b, t + 1), b[t + Store(b, t + 1)]) = (1, 2);", 0)]
    [InlineData("(ChosenByACallee(a, b, t), b[t + Store(b, t)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, 3), b[t + Store(b, 3)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[Warp.ShuffleSync(0xFu, t, 0)]) = (1, 2);", 0)]
    [InlineData("(ChosenInABlock(a, b, t), b[t + Suspender(b)]) = (1, 2);", 0)]
    [InlineData("(ChosenByACallee(a, b, t), b[Warp.ShuffleSync(0xFu, t, 0)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[t + Store(b, t + 64)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[t + Store(a, t)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[t + Store(b, t * 2)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[t + Store(b, x)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[Warp.ShuffleSync(0xFu, (t = 3) + (b[t] = 0), 0)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[Warp.ShuffleSync(0xFu, c ? (b[t] = 0) : 0, 0)]) = (1, 2);", 0)]
    [InlineData("(Chosen(a, b, t), b[t + StoreUnlessNegative(b, t)]) = (1, 2);", 0)]
    [InlineData("(Logged(a, b, t), b[Warp.ShuffleSync(0xFu, b[t], 0)]) = (1, 2);", 0)]
    [InlineData("(Logged(a, b, t), b[t + Store(b, t)]) = (1, 2);", 0)]
    [InlineData("(Logged(a, b, t), b[Warp.ShuffleSync(0xFu, t, 0)]) = (1, 2);", 0)]
    [InlineData("(Logged(a, b, t), b[Warp.ShuffleSync(0xFu, b[t + 1], 0)]) = (1, 2);", 0)]
    [InlineData("(Logged(a, b, t), b[t + b[t]], a[Warp.ShuffleSync(0xFu, t, 0)]) = (1, 2, 3);", 0)]
    [InlineData("((c ? ref a[0] : ref b[0])!, b[Warp.ShuffleSync(0xFu, (c = false) ? 1 : 0, 0)]!) = (1, 2);", 0)]
    [InlineData("((c ? ref a[0] : ref b[0]), b[Warp.ShuffleSync(0xFu, (c = false) ? 1 : 0, 0)]) = (1, 2);", 0)]
    [InlineData("((c ? ref (a[0]) : ref b![0]!)!, b[Warp.ShuffleSync(0xFu, t, 0)!]) = (1, 2);", 0)]
    [InlineData("((c ? ref a[0] : ref b[0]), x) = (Warp.ShuffleSync(0xFu, t, 0)!, 1)!;", 1)]
    [InlineData("((c ? ref a[0] : ref b[0]), b[Warp.ShuffleSync(0xFu, t, 0)]) = (1, 2);", 0)]
    [InlineData("((c ? ref a[t] : ref b[t]), b[x], x) = (1, 2, Warp.ShuffleSync(0xFu, (x += 1) * 0, 0));", 1)]
    [InlineData("((c ? ref a[t] : ref b[t]), b[x++], n) = (1, 2, Warp.ShuffleSync(0xFu, x, 0));", 1)]
    [InlineData("((c ? ref a[t] : ref b[t]), b[x], b[Warp.ShuffleSync(0xFu, x++, 0)]) = (1, 2, 3);", 0)]
    [InlineData("((t >= 0 ? ref a[0] : ref b[0]), b[t = 1]) = (1, Warp.ShuffleSync(0xFu, 5, 0));", 1)]
    [InlineData("int y = 0; ((t >= 0 ? ref x : ref y), b[t = 1]) = (1, Warp.ShuffleSync(0xFu, 5, 0));", 0)]
    [InlineData("((t >= 0 ? ref a[0] : ref b[0]), b[t = 1]) = (1, Warp.ShuffleSync(0xFu, 5, 0) + t);", 1)]
    [InlineData("((t >= 0 ? ref a[0] : ref b[0]), b[t = 1]) = (t, Warp.ShuffleSync(0xFu, 5, 0));", 1)]
    [InlineData("((t >= 0 ? ref a[0] : ref b[0]), b[t = 1]) = (1, Warp.ShuffleSync(0xFu, t, 0));", 1)]
    [InlineData("((t >= 0 ? ref a[0] : ref b[0]), b[t = 1]) = (1, t * 2 + Warp.ShuffleSync(0xFu, 5, 0));", 1)]
    [InlineData("((t >= 0 ? ref a[0] : ref b[0]), b[t = 1]) = (t * 2, Warp.ShuffleSync(0xFu, 5, 0));", 1)]
    [InlineData("((t >= 0 ? ref a[0] : ref b[0]), b[t = x]) = (1, Warp.ShuffleSync(0xFu, x++, 0));", 1)]
    [InlineData("((t >= 0 ? ref a[0] : ref b[0]), b[t = 1]) = (1, Suspender(a));", 1)]
    [InlineData("((t >= 0 ? ref a[0] : ref b[0]), b[t = b[0]]) = (1, Warp.ShuffleSync(0xFu, 5, 0));", 1)]
    [InlineData("(v[t], x) = (Warp.ShuffleSync(0xFu, (t += 1) * 0, 0), 1);", 0)]
    [InlineData("(v[t], x) = (Warp.ShuffleSync(0xFu, (v = w)[0], 0), 1);", 0)]
    [InlineData("(v[t], x) = (Warp.ShuffleSync(0xFu, Refill(ref v), 0), 1);", 0)]
    [InlineData("(v[t], x) = (Warp.ShuffleSync(0xFu, 5, 0) + (v = w).Length, 1);", 0)]
    [InlineData("(v[t], x) = (Warp.ShuffleSync(0xFu, 5, 0) + Refill(ref v), 1);", 0)]
    [InlineData("(v[t], x) = (Warp.ShuffleSync(0xFu, 5, 0) + Put(out v, w), 1);", 0)]
    [InlineData("(v[t], x) = (Warp.ShuffleSync(0xFu, 5, 0), (v = w)[t]);", 0)]
    [InlineData("(v[t], x) = ((v = w)[t], Warp.ShuffleSync(0xFu, 5, 0));", 0)]
    [InlineData("v[t] = Warp.ShuffleSync(0xFu, 5, 0) + Refill(ref v);", 0)]
    [InlineData("(v[t], b[(v = w).Length]) = (Warp.ShuffleSync(0xFu, 5, 0), 1);", 0)]
    [InlineData("(v[t], b[(v = w).Length]) = (Warp.ShuffleSync(0xFu, v[0], 0), 1);", 0)]
    [InlineData("(v[t], b[t + Refill(ref v)], x) = (1, 2, Warp.ShuffleSync(0xFu, 5, 0));", 0)]
    [InlineData("(v[t], b[t + Put(out v, w)], x) = (1, 2, Warp.ShuffleSync(0xFu, 5, 0));", 0)]
    [InlineData("(v[t], b[t + Put(out v, w)], x) = (1, 2, Suspender(a));", 0)]
    [InlineData("(v[t], b[(v = w)[0]], x) = (1, 2, Suspender(a));", 0)]
    [InlineData("(v[t], b[(v = w)[0]], b[Warp.ShuffleSync(0xFu, 0, 0)]) = (1, 2, 3);", 0)]
    [InlineData("(v[(v = w)[0]], x) = (Warp.ShuffleSync(0xFu, 5, 0), 1);", 0)]
    [InlineData("(v[(v = w).Length - 1], x) = (Warp.ShuffleSync(0xFu, 5, 0), 1);", 0)]
    [InlineData("(v[(v = w).Length - 1 + t], x) = (Warp.ShuffleSync(0xFu, t++, 0), 1);", 0)]
    [InlineData("(v[(v = w)[0]], x) = (Fill(a), 1);", 0)]
    [InlineData("(v[Warp.ShuffleSync(0xFu, t, 0) + (v = w).Length], x) = (1, 2);", 0)]
    [InlineData("(v[Warp.ShuffleSync(0xFu, (v = w)[0], 0)], x) = (1, 2);", 0)]
    [InlineData("(alias[Warp.ShuffleSync(0xFu, (alias = w)[0], 0)], x) = (1, 2);", 0)]
    [InlineData("(alias[(alias = w)[0]], x) = (Warp.ShuffleSync(0xFu, 5, 0), 1);", 0)]
    [InlineData("(v[Warp.ShuffleSync(0xFu, t, 0)], x) = (1, (v = w)[0]);", 0)]
    [InlineData("(w[t], x) = (Warp.ShuffleSync(0xFu, (v = w)[0], 0), 1);", 0)]
    [InlineData("(alias[t], x) = (Fill(a), 1);", 0)]
    [InlineData("(alias[t], x) = (Warp.ShuffleSync(0xFu, 5, 0) + Refill(ref alias), 1);", 0)]
    [InlineData("(alias[t], x) = (Warp.ShuffleSync(0xFu, 5, 0) + Put(out alias, w), 1);", 0)]
    [InlineData("(alias[t], x) = (Warp.ShuffleSync(0xFu, 5, 0), (alias = w)[t]);", 0)]
    [InlineData("(alias[t], x) = ((alias = w)[t], Warp.ShuffleSync(0xFu, 5, 0));", 0)]
    [InlineData("(alias[t], b[t + Refill(ref alias)], x) = (1, 2, Warp.ShuffleSync(0xFu, 5, 0));", 0)]
    [InlineData("(alias[t], b[t + Put(out alias, w)], x) = (1, 2, Warp.ShuffleSync(0xFu, 5, 0));", 0)]
    [InlineData("(alias[t], b[t + Put(out alias, w)], x) = (1, 2, Warp.ShuffleSync(0xFu, alias[0], 0));", 0)]
    [InlineData("(alias[t], x) = (Fill(a) + (a[t] = 3), 1);", 0)]
    [InlineData("(alias[t], x) = (FillSpan(alias) + Suspender(a), 1);", 0)]
    [InlineData("(alias[t], x) = (Warp.ShuffleSync(0xFu, (alias = w)[0], 0), 1);", 0)]
    [InlineData("(alias[t], x) = (Refill(ref alias) + Suspender(a), 1);", 0)]
    [InlineData("(alias[t], x) = (Refill(ref v) + Suspender(a), 1);", 0)]
    [InlineData("spans[t].N ??= Suspender(a);", 0)]
    [InlineData("spans[t].N ??= (spans = cells)[0].X + Suspender(a);", 0)]
    [InlineData("spans[(spans = cells)[0].X].N ??= Suspender(a);", 0)]
    [InlineData("spans[(spans = cells).Length].N ??= Suspender(a);", 0)]
    [InlineData("(Slot(a, t), v[x], b[Warp.ShuffleSync(0xFu, t, 0)]) = (1, 2, 3);", 0)]
    [InlineData("(Slot(a, t), v[x], b[Warp.ShuffleSync(0xFu, x++, 0)]) = (1, 2, 3);", 0)]
    [InlineData("(Slot(a, t), v[Warp.ShuffleSync(0xFu, t, 0)]) = (1, 2);", 0)]
    [InlineData("(Slot(a, t), v[Warp.ShuffleSync(0xFu, (v = w)[0], 0)]) = (1, 2);", 0)]
    [Scenario(TestScenario.SadPath)]
    public async Task FrameUnholdableSplit_TargetOnTheStateMachine_IsReportedForASplitInTheValueOfASelectedOne(
        string statement, int expectedCount)
    {
        var source = SplitTargetSource(statement, readsMask: false);

        var diagnostics = await GetCuri0062Async(source, []);

        Assert.Equal(expectedCount, diagnostics.Length);
        Assert.All(diagnostics,
            d => Assert.Equal(SpanOfAssignmentTarget(source, statement), d.Location.GetLineSpan().Span));
    }

    // In a stack kernel that reads the mask, only a deconstruction whose targets are bound is accepted: a setter of a
    // selected variable, a split on one branch of an operator, ??= and a user-defined && stay reported
    // mutant: asking DeconstructionTargets.BindsBeforeValue in KeepsOrderOnStacks accepts the setters and the &&
    [Theory]
    [InlineData("(Slot(b, t), x) = (Suspender(a), 1);", 0)]
    [InlineData("(Slot(b, t), x) = ((a[0] > 0 ? 1 : 2) + Suspender(a), 1);", 0)]
    [InlineData("(Slot(b, t), x) = (Suspender(a) > 0 ? 1 : 2, 1);", 0)]
    [InlineData("(Slot(b, t), x) = (a[0] > 0 ? Suspender(a) : 0, 1);", 1)]
    [InlineData("(Slot(b, t), x) = (a[0] > 0 ? 0 : Suspender(a), 1);", 1)]
    [InlineData("(Slot(b, t), x) = ((a[0] > 0 && Suspender(a) > 0) ? 1 : 2, 1);", 1)]
    [InlineData("(Slot(b, t), x) = ((a[0] > 0 || Suspender(a) > 0) ? 1 : 2, 1);", 1)]
    [InlineData("(Slot(b, t), a[Suspender(a)]) = (1, 2);", 0)]
    [InlineData("(Slot(a, t++), b[t + Warp.ShuffleSync(0xFu, (b = a)[t], 0)]) = (3, 5);", 0)]
    [InlineData("(CellOf(cells, t).Prop, x) = (Suspender(a), 1);", 1)]
    [InlineData("(CellOf(cells, t)!.Prop!, x) = (Suspender(a), 1);", 1)]
    [InlineData("CellOf(cells, t).N ??= Suspender(a);", 1)]
    [InlineData("CellOf(cells, t).N ??= a[0] > 0 ? Suspender(a) : 0;", 1)]
    [InlineData("TruthOf(truths, t) = Left() && Right(a);", 1)]
    [Scenario(TestScenario.Boundary)]
    public async Task FrameUnholdableSplit_TargetInAStackKernelWithTheMask_IsReportedUnlessADeconstructionBindsIt(
        string statement, int expectedCount) =>
        Assert.Equal(expectedCount,
            (await GetCuri0062OnBothStacksAsync(SplitTargetSource(statement, readsMask: true))).Length);

    // The lines and columns, start and end, of the left side of the first assignment of the statement whose target is
    // more than a local (the others only take the result): where the split after a selected target is reported
    private static LinePositionSpan SpanOfAssignmentTarget(string source, string statement)
    {
        var target = SyntaxFactory.ParseStatement(statement)
            .DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .First(static assignment => assignment.Left is not IdentifierNameSyntax)
            .Left.Span;
        var start = source.IndexOf(statement, StringComparison.Ordinal);
        return SourceText.From(source).Lines.GetLinePositionSpan(new TextSpan(start + target.Start, target.Length));
    }

    // A kernel with one statement whose target or value holds a split
    private static string SplitTargetSource(string statement, bool readsMask) => $$"""
        #nullable enable
        using System;
        using System.Runtime.CompilerServices;
        using Kassyi.Curius.Core;

        namespace FrameUnholdableSplitTarget;

        [InlineArray(2)]
        public struct Buffer2
        {
            private int _element0;
        }

        public struct Cell
        {
            public int X;
            public int? N;
            public Buffer2 Buffer;

            public int Prop
            {
                set => X = value;
            }
        }

        public readonly struct Truth
        {
            public int Value => 1;

            public static Truth operator &(Truth left, Truth right) => left;

            public static Truth operator |(Truth left, Truth right) => left;

            public static bool operator true(Truth value) => true;

            public static bool operator false(Truth value) => false;
        }

        public static partial class Kernels
        {
            [GpuDeviceFunction]
            private static int Suspender(int[] cells)
            {
                Gpu.SyncThreads();
                return cells[0];
            }

            [GpuDeviceFunction]
            private static Truth Left() => default;

            [GpuDeviceFunction]
            private static Truth Right(int[] cells)
            {
                Gpu.SyncThreads();
                return default;
            }

            [GpuDeviceFunction]
            private static ref int Slot(int[] cells, int i) => ref cells[i];

            [GpuDeviceFunction]
            private static ref int Chosen(int[] cells, int[] order, int i) => ref cells[order[i]];

            [GpuDeviceFunction]
            private static ref int ChosenInABlock(int[] cells, int[] order, int i)
            {
                return ref cells[order[i]];
            }

            [GpuDeviceFunction]
            private static ref int ChosenByACallee(int[] cells, int[] order, int i) => ref Chosen(cells, order, i);

            [GpuDeviceFunction]
            private static ref int Logged(int[] cells, int[] log, int i)
            {
                log[i] = 1;
                return ref cells[i];
            }

            [GpuDeviceFunction]
            private static int Store(int[] cells, int i)
            {
                cells[i] = 0;
                Gpu.SyncThreads();
                return 0;
            }

            [GpuDeviceFunction]
            private static int StoreUnlessNegative(int[] cells, int i)
            {
                Gpu.SyncThreads();
                if (i < 0)
                {
                    return 0;
                }

                cells[i] = 0;
                return 0;
            }

            [GpuDeviceFunction]
            private static int Clamp(int i) => i < 0 ? 0 : i;

            // Reads no memory: the element is named by the parameters, through a local and two calls
            [GpuDeviceFunction]
            private static ref int Clamped(int[] cells, int i)
            {
                int k = Clamp(i);
                if (k > 100)
                {
                    k = 100;
                }

                return ref Slot(cells, k);
            }

            [GpuDeviceFunction]
            private static int Fill(int[] cells)
            {
                cells[ThreadIndex.X] = 3;
                Gpu.SyncThreads();
                return 1;
            }

            [GpuDeviceFunction]
            private static int FillSpan(Span<int> span)
            {
                span[ThreadIndex.X] = 3;
                return 1;
            }

            [GpuDeviceFunction]
            private static int Refill(ref Span<int> span)
            {
                span = span.Slice(1);
                return 1;
            }

            [GpuDeviceFunction]
            private static int Put(out Span<int> span, Span<int> other)
            {
                span = other;
                return 1;
            }

            [GpuDeviceFunction]
            private static ref Cell CellOf(Cell[] cells, int i) => ref cells[i];

            [GpuDeviceFunction]
            private static ref Truth TruthOf(Truth[] truths, int i) => ref truths[i];

            [GpuKernel]
            public static void Pick(int[] a, int[] b, int[,] grid, Cell[] cells, Truth[] truths, Span<int> v,
                Span<int> w, Span<Cell> spans, ref Span<int> alias)
            {
                {{(readsMask ? "if (Warp.ActiveMask() == 0u) { return; }" : "")}}
                int t = ThreadIndex.X;
                int x = 0;
                int? n = null;
                bool? flag = null;
                bool c = true;
                {{statement}}
                b[t] += x + (n ?? 0) + (flag == true ? 1 : 0) + (c ? 1 : 0);
            }
        }
        """;

    // A device function that only kernels on stacks reach follows the same rule, as no kernel falls back to a state
    // machine while no project switch is set
    // mutant: asking for the attribute of a kernel reports the value without a condition too
    [Theory]
    [InlineData("Suspender(a)", 0)]
    [InlineData("a[0] > 0 ? Suspender(a) : 0", 1)]
    [Scenario(TestScenario.SadPath)]
    public async Task FrameUnholdableSplit_DeconstructionInAStackDeviceFunctionWithTheMask_FollowsTheKernelRule(
        string value, int expectedCount)
    {
        const string Kernel = "    [GpuKernel]";
        var source = RoslynTestUtility.ReadTestCase("Analyzers/BarrierUsage/StackDeconstructionValueKernels.cu.cs");
        Assert.Contains(Kernel, source, StringComparison.Ordinal);
        source = source
            .Replace("= (Suspender(a), 1);", "= (" + value + ", 1);", StringComparison.Ordinal)
            .Replace(Kernel, "    [GpuKernel] public static void Run(int[] a, int[] b) => Pick(a, b);\n" +
                             "    [GpuDeviceFunction]", StringComparison.Ordinal);

        var curi0062 = await GetCuri0062Async(source,
            new Dictionary<string, string> { ["build_property.CuriusNativeStacksAvailable"] = "true" });

        Assert.Equal(expectedCount, curi0062.Length);
    }

    // A target selected by reference and a span that the value makes before the same split are reported once, at the
    // target, which C# selects first
    // mutant: reporting the held span without asking for the assignment reports the split twice
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task FrameUnholdableSplit_RefTargetAndHeldSpanBeforeOneSplit_IsReportedOnceAtTheTarget()
    {
        const string source = """
            using System;
            using Kassyi.Curius.Core;

            namespace FrameUnholdableTwoContexts;

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                private static int Reduce(int[] shared)
                {
                    shared[ThreadIndex.X] = 100;
                    Gpu.SyncThreads();
                    return 1;
                }

                [GpuDeviceFunction]
                private static ref int Slot(int[] cells, int i) => ref cells[i];

                [GpuDeviceFunction]
                private static int ReadSpan(Span<int> span, int value) => span[0] + value;

                [GpuKernel]
                public static void Both(int[] a)
                {
                    Slot(a, ThreadIndex.X) = ReadSpan(a.AsSpan(1), Reduce(a));
                }

                [GpuKernel]
                public static void SpanOnly(int[] a)
                {
                    a[ThreadIndex.X] = ReadSpan(a.AsSpan(1), Reduce(a));
                }
            }
            """;

        var compilation = RoslynTestUtility.CreateCompilation(source);
        var diagnostics = await compilation
            .WithAnalyzers([s_analyzer], new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider("Cpu")))
            .GetAnalyzerDiagnosticsAsync();

        var reported = diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id)
            .Select(static d => d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["Slot(a, ThreadIndex.X)", "a.AsSpan(1)"], reported);
    }

    private static Task<Diagnostic[]> GetCuri0062OnBothStacksAsync(string source) =>
        GetCuri0062Async(source, new Dictionary<string, string>
        {
            ["build_property.CuriusNativeBarrierModel"] = "Stack",
            ["build_property.CuriusManagedBarrierModel"] = "Stack"
        });

    private static async Task<Diagnostic[]> GetCuri0062Async(string source, Dictionary<string, string> options)
    {
        var compilation = RoslynTestUtility.CreateCompilation(source);
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var diagnostics = await compilation
            .WithAnalyzers([s_analyzer], new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider("Cpu", options)))
            .GetAnalyzerDiagnosticsAsync();

        return diagnostics
            .Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id)
            .ToArray();
    }

    private static string StackDifferentialKernelsPath([System.Runtime.CompilerServices.CallerFilePath] string caller = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(caller)!, "..", "Differential",
            "SplitOperandOrderStackDifferentialKernels.cu.cs"));

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ReselectedReceiverStructCallWithSuspendingArg_CpuAndCuda_ReportsCuri0062(string dialect)
    {
        const string Source = """
            using Kassyi.Curius.Core;

            namespace ReselectedReceiverSuspendingArg;

            public partial struct Counter
            {
                public int X;

                [GpuDeviceFunction]
                public int AddGet(int v)
                {
                    X += v;
                    return X;
                }
            }

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                private static ref Counter RefTo(ref Counter s, ref int log)
                {
                    log = 42;
                    return ref s;
                }

                [GpuDeviceFunction]
                private static int SuspendingStatic(int v)
                {
                    Gpu.SyncThreads();
                    return v + 1;
                }

                [GpuKernel]
                public static void CallSite(int[] r)
                {
                    var s = new Counter { X = 10 };
                    int log = 0;
                    r[ThreadIndex.X] = RefTo(ref s, ref log).AddGet(SuspendingStatic(log));
                }
            }
            """;

        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var diagnostics = await compilation
            .WithAnalyzers([s_analyzer], new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider(dialect)))
            .GetAnalyzerDiagnosticsAsync();

        var curi0062 = Assert.Single(diagnostics, static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id);
        Assert.Contains(
            "receiver is selected by a call, a property or a ref conditional",
            curi0062.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task DefensiveCopyOrKeptSpanStructCallWithWarpShuffle_CpuAndCuda_ReportsNoCuri0062(string dialect)
    {
        const string Source = """
            using System;
            using Kassyi.Curius.Core;

            namespace DefensiveCopyAndKeptSpan;

            public partial struct Counter
            {
                public int X;

                [GpuDeviceFunction]
                public int AddGet(int v)
                {
                    X += v;
                    return X;
                }
            }

            public static partial class Kernels
            {
                [GpuDeviceFunction]
                private static ref readonly Counter RefReadOnlyTo(in Counter s, ref int log)
                {
                    log = 42;
                    return ref s;
                }

                [GpuKernel]
                public static void DefensiveCopyCall(int[] r)
                {
                    var s = new Counter { X = 10 };
                    int log = 0;
                    r[ThreadIndex.X] = RefReadOnlyTo(in s, ref log).AddGet(Warp.ShuffleSync(0xFu, log, 0));
                }

                [GpuKernel]
                public static void KeptSpanCall(Counter[] items, int[] r)
                {
                    int log = 0;
                    Span<Counter> spanLocal = items;
                    r[ThreadIndex.X] = spanLocal[0].AddGet(Warp.ShuffleSync(0xFu, log, 0));
                }
            }
            """;

        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var diagnostics = await compilation
            .WithAnalyzers([s_analyzer], new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider(dialect)))
            .GetAnalyzerDiagnosticsAsync();

        Assert.DoesNotContain(diagnostics, static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id);
        Assert.DoesNotContain(
            diagnostics,
            static d => d.Location.GetMappedLineSpan().StartLinePosition.Line is >= 25 and <= 31);
    }

    private static List<(DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn)>
        GeneratorRanges(KernelDiagnosticsRun run, string id) =>
        run.Generator
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Generator, d))
            .ToImmutableArray()
            .Ranges(id)
            .OrderBy(static r => r.StartLine)
            .ToList();

    private static async Task<IReadOnlyList<(string Id, int StartLine, int StartCol, int EndLine, int EndCol)>>
        RunReportedAsync(string relativeTestCasePath, string dialect = "Cuda")
    {
        var all = await RunAsync(relativeTestCasePath, dialect);
        return all
            .Where(static d => d.Id == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id)
            .ToList();
    }

    private static async Task<IReadOnlyList<(string Id, int StartLine, int StartCol, int EndLine, int EndCol)>> RunAsync(
        string relativeTestCasePath, string dialect = "Cuda")
    {
        var diagnostics = await GeneratorTestRunner
            .TestAnalyzer(relativeTestCasePath, s_analyzer)
            .WithDialect(dialect)
            .GetDiagnosticsAsync();

        return diagnostics
            .Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d))
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .ThenBy(static d => d.Id, StringComparer.Ordinal)
            .ToList();
    }
}
