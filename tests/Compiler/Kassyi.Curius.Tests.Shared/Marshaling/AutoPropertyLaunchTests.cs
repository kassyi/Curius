using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Tests.Shared.Marshaling;

/// <summary>
/// Runs the kernels whose struct arguments hold arrays or a nested struct behind an auto-property and compares the
/// values with what C# gives (#2617). The CPU project runs them native and managed, the CUDA project on the GPU.
/// </summary>
[Category(TestCategory.Runtime)]
public class AutoPropertyLaunchTests : TranspilerTestBase
{
    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoPropertyKernel_RefArrayBesideAutoPropertyStruct_MatchesCSharp(bool forceManaged)
    {
        int[] shared = [1, 2];
        var pair = new AutoPropertyPair { A = shared, B = [1, 2] };
        var o = new int[2];

        Run(forceManaged, () => AutoPropertyMarshalingKernels.LaunchAutoPropertyKernel(
            ref shared, pair, o, blockDimX: 1));

        Assert.Equal([1, 0], o);
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedAutoPropertyKernel_StructHeldInAutoProperty_ReadsItsArray(bool forceManaged)
    {
        var outer = new AutoPropertyOuter { I = new AutoPropertyInner { Items = [7, 8] }, N = 5 };
        var o = new int[1];

        Run(forceManaged, () => AutoPropertyMarshalingKernels.LaunchNestedAutoPropertyKernel(
            outer, o, blockDimX: 1));

        Assert.Equal([12], o);
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GetOnlyAutoPropertyKernel_RefStruct_KeepsTheArray(bool forceManaged)
    {
        int[] items = [10, 0];
        var h = new AutoPropertyGetOnly(items);
        var o = new int[1];

        Run(forceManaged, () => AutoPropertyMarshalingKernels.LaunchGetOnlyAutoPropertyKernel(
            ref h, o, blockDimX: 1));

        Assert.Equal([10], o);
        Assert.Same(items, h.A);
        Assert.Equal([10, 20], items);
    }

    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
