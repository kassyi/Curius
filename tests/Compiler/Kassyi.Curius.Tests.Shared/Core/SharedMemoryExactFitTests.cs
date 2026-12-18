#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// Runs <see cref="SharedMemoryExactFitKernels"/> on CUDA and on both CPU paths, native and managed: a kernel whose
/// static shared memory fills the 48 KB of a block exactly builds and gives the same values on every path. On CUDA the
/// build itself is the check that ptxas accepts the size that CURI0129 does not report.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class SharedMemoryExactFitTests : TranspilerTestBase
{
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void StaticDeclaration_FillsTheBlockExactly_MirrorsTheTile(bool forceManaged)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");
        var output = new float[SharedMemoryExactFitKernels.Count];

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            SharedMemoryExactFitKernels.LaunchExactFitKernel(output, blockDimX: 256);
        }

        Assert.Equal(
            Enumerable.Range(0, SharedMemoryExactFitKernels.Count)
                .Select(static i => SharedMemoryExactFitKernels.Count - 1 - i + 0.5f),
            output);
    }
}
