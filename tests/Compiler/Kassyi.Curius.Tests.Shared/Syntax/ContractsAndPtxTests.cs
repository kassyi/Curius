using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Tests.Shared.Syntax;

public partial class ContractsAndPtxTests : TranspilerTestBase
{
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    public void InlinePtx_KernelLaunch_WritesExpectedValueOrThrowsNotSupportedException()
    {
        uint[] data = [0];
        if (CurrentDialect.Capabilities.HasFlag(DialectCapabilities.InlineAssembly))
        {
            ContractsAndPtxKernels.LaunchInlinePtxKernel(data);
            Assert.Equal(999u, data[0]);
        }
        else
        {
            var ex = Assert.Throws<NotSupportedException>(
                () => ContractsAndPtxKernels.LaunchInlinePtxKernel(data));
            Assert.Contains("Gpu.InlinePtx", ex.Message);
        }
    }

    [Fact]
    [Category(TestCategory.Syntax)]
    public void Transpile_ConstexprPropagation_EmitsFoldedConstantValue()
    {
        var (cudaSource, diagnostics) = TranspileTestRunner.TranspileMethod<ContractsAndPtxTarget>(
            nameof(ContractsAndPtxTarget.ConstexprPropagation), dialect: CurrentDialect);

        Assert.Empty(diagnostics);
        // TileSize * 2 is a constant, written as its value (#722); the target is not a [GpuKernel], so its array
        // parameter may be null and the write is checked (#706)
        Assert.Matches(@"__curius_array_at\(\w*output, 0, ""[^""]*""\)=64;", cudaSource);
    }

    [Fact]
    [Category(TestCategory.Syntax)]
    public void Transpile_WmmaTensorCores_EmitsPtxOrUnsupportedComment()
    {
        var (cudaSource, diagnostics) = TranspileTestRunner.TranspileMethod<ContractsAndPtxTarget>(
            nameof(ContractsAndPtxTarget.WmmaTensorCores), dialect: CurrentDialect);

        // The analyzer warns about the call in the CPU dialect (DialectDiagnosticsTests); the transpiler reports nothing
        Assert.Empty(diagnostics);
        if (CurrentDialect.Capabilities.HasFlag(DialectCapabilities.InlineAssembly))
        {
            Assert.Contains("// wmma.mma.sync.aligned.row.col.m16n16k16.f32.f32", cudaSource);
        }
        else
        {
            Assert.Contains("__curius_unsupported(", cudaSource);
            Assert.DoesNotContain("wmma.mma", cudaSource);
        }
    }
}

public class ContractsAndPtxTarget
{
    public const int TileSize = 32;

    public static void ConstexprPropagation(int[] output)
    {
        output[0] = TileSize * 2;
    }

#pragma warning disable CURI0018 // Roslyn TranspileMethod input (not invoked on host or compiled by nvcc)
    public static void WmmaTensorCores(uint[] output)
    {
        Gpu.InlinePtx("// wmma.mma.sync.aligned.row.col.m16n16k16.f32.f32");
        output[0] = 16u;
    }
#pragma warning restore CURI0018
}


