using System;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// The scenarios of <see cref="PackedViewFieldTests"/> on the managed fallback, which runs the C# body: the third path,
/// next to the native CPU and CUDA ones, that must give the same values. A null array field throws on the native path
/// and on this one (CUDA traps, which leaves the context of the test process unusable).
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Collection(TestCollections.GlobalStateSequential)]
public class PackedViewFieldManagedTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(PackedViewFieldScenarios.Names), MemberType = typeof(PackedViewFieldScenarios))]
    public void PackedViewField_ManagedExecution_GivesTheCSharpValues(string scenario) =>
        PackedViewFieldScenarios.Run(scenario, ManagedKernelRun.Run);

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ElementAndLengthKernel_NullArrayField_ThrowsNullReference(bool forceManaged)
    {
        // The check stays on the copy: a null proxy copied out of the field is still null
        var p = PackedViewFieldScenarios.NewArrays();
        p[2].A = null!; // Intentionally null: the kernel must stop at the null check, on the copy as on the field
        var o = new int[4];
        Action<Action> run = forceManaged ? ManagedKernelRun.Run : static launch => launch();

        Assert.Throws<NullReferenceException>(() =>
            run(() => PackedViewFieldKernels.LaunchElementAndLengthKernel(p, o, blockDimX: 4)));
    }
}
