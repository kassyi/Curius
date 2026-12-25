using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="ManagedMemberStopKernels"/> on the managed path and as plain C#: a launch that reaches a
/// member without a copy throws before the kernel runs (#1073).
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class ManagedMemberStopManagedTests : TranspilerTestBase
{
    // mutant: ManagedMemberCopies.cs:FindInUses `return default;` before the loop (ThroughCopy)
    // mutant: ManagedMemberCopies.cs:ListMembersWithoutCopy `return default;` (LibraryMember)
    // mutant: ManagedMemberCopies.cs:HoldsBlockOutside `=> false` (LibraryFunction)
    // mutant: ManagedMemberCopies.cs:FindUses skips the target of a macro (MacroTarget, MacroTargetInCopy)
    // mutant: ManagedMemberCopies.cs:AddMembersOfTypeArguments `return;` first (Generic...)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(nameof(ManagedMemberStopKernels.ConstructorKernel), "MemberStopBox constructor",
        "MemberStopBox constructor")]
    [InlineData(nameof(ManagedMemberStopKernels.ConstructorBarrierKernel), "MemberStopBox constructor",
        "Gpu.SyncThreads()")]
    [InlineData(nameof(ManagedMemberStopKernels.ThroughCopyKernel), "MemberStopBox constructor",
        "MemberStopHolder.Boxed")]
    [InlineData(nameof(ManagedMemberStopKernels.ThroughFunctionKernel), "MemberStopBox constructor",
        "MemberStopBox constructor")]
    [InlineData(nameof(ManagedMemberStopKernels.LibraryMemberKernel), "LibMacroBox constructor",
        "LibMacroBox constructor")]
    [InlineData(nameof(ManagedMemberStopKernels.LibraryFunctionKernel), "LibMacroBox.Box",
        "LibMacroBox.Box")]
    [InlineData(nameof(ManagedMemberStopKernels.MacroTargetKernel), "MemberStopBox constructor",
        "operator macro")]
    [InlineData(nameof(ManagedMemberStopKernels.MacroTargetInCopyKernel), "MemberStopBox constructor",
        "MemberStopTargetScope.Dispose")]
    [InlineData(nameof(ManagedMemberStopKernels.GenericConstructorKernel), "MemberStopResource.Dispose",
        "MemberStopResource.Dispose")]
    [InlineData(nameof(ManagedMemberStopKernels.GenericPropertyKernel), "MemberStopResource.Dispose",
        "MemberStopResource.Dispose")]
    [InlineData(nameof(ManagedMemberStopKernels.GenericDisposeKernel), "MemberStopResource.Dispose",
        "MemberStopResource.Dispose")]
    [InlineData(nameof(ManagedMemberStopKernels.GenericNestedKernel), "MemberStopResource.Dispose",
        "MemberStopResource.Dispose")]
    [InlineData(nameof(ManagedMemberStopKernels.GenericNewKernel), "MemberStopFresh constructor",
        "MemberStopFresh constructor")]
    public void Launch_MemberWithoutCopy_ThrowsAndNamesTheMember(string kernel, string member,
        string plainReason)
    {
        var result = new int[1];

        var managed = Assert.Throws<NotSupportedException>(() => ManagedKernelRun.Run(() => Launch(kernel, result)));
        Assert.Contains(member, managed.Message, StringComparison.Ordinal);
        Assert.Contains("CURI0138", managed.Message, StringComparison.Ordinal);

        // Plain C# stops at the first obstacle: a barrier, or the member that reaches the constructor
        // mutant: KernelHostModel.cs:FindCSharpObstacle without the member
        using (GpuExecution.Use(KernelExecution.CSharp))
        {
            var plain = Assert.Throws<CSharpExecutionUnsupportedException>(() => Launch(kernel, result));
            Assert.Contains(plainReason, plain.Message, StringComparison.Ordinal);
        }

        Assert.Equal([0], result);
    }

    private static void Launch(string kernel, int[] result)
    {
        switch (kernel)
        {
            case nameof(ManagedMemberStopKernels.ConstructorKernel):
                ManagedMemberStopKernels.LaunchConstructorKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.ConstructorBarrierKernel):
                ManagedMemberStopKernels.LaunchConstructorBarrierKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.ThroughCopyKernel):
                ManagedMemberStopKernels.LaunchThroughCopyKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.ThroughFunctionKernel):
                ManagedMemberStopKernels.LaunchThroughFunctionKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.LibraryMemberKernel):
                ManagedMemberStopKernels.LaunchLibraryMemberKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.LibraryFunctionKernel):
                ManagedMemberStopKernels.LaunchLibraryFunctionKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.MacroTargetKernel):
                ManagedMemberStopKernels.LaunchMacroTargetKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.MacroTargetInCopyKernel):
                ManagedMemberStopKernels.LaunchMacroTargetInCopyKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.GenericConstructorKernel):
                ManagedMemberStopKernels.LaunchGenericConstructorKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.GenericPropertyKernel):
                ManagedMemberStopKernels.LaunchGenericPropertyKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.GenericDisposeKernel):
                ManagedMemberStopKernels.LaunchGenericDisposeKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.GenericNestedKernel):
                ManagedMemberStopKernels.LaunchGenericNestedKernel(result, blockDimX: 1);
                break;
            case nameof(ManagedMemberStopKernels.GenericNewKernel):
                ManagedMemberStopKernels.LaunchGenericNewKernel(result, blockDimX: 1);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kernel), kernel, "No such kernel.");
        }
    }

    // The same comparison without a macro, sorted by C# itself: the counts show on which element and in which order
    // Sort called it
    // mutant: ManagedMemberCopyWriter.cs:WriteKey a copy of _value calls the copy
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Sort_ManagedComparisonThatWritesTheKey_KeepsWhatItWrote()
    {
        var values = new int[40];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = i * 7 % 10;
        }

        var expected = Array.ConvertAll(values, static v => new PlainCountingKey { V = v });
        expected.AsSpan().Sort();
        var counts = new int[values.Length];

        ManagedKernelRun.Run(() => ManagedMemberStopKernels.LaunchCountingSortKernel(values, counts, blockDimX: 1));

        Assert.Equal(Array.ConvertAll(expected, static key => key.V), values);
        Assert.Equal(Array.ConvertAll(expected, static key => key.Count), counts);
    }

    private struct PlainCountingKey : IComparable<PlainCountingKey>
    {
        public int V;
        public int Count;

        public int CompareTo(PlainCountingKey other)
        {
            Count++;
            return V - other.V;
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedScopedVariable_RunsItsDispose()
    {
        var result = new int[2];

        ManagedKernelRun.Run(() => ManagedMemberStopKernels.LaunchScopedUsingKernel(result, blockDimX: 1));

        Assert.Equal([0, 8], result);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Property_ManagedUnscopedRef_GivesTheField()
    {
        var result = new int[2];

        ManagedKernelRun.Run(() => ManagedMemberStopKernels.LaunchUnscopedPropertyKernel(result, blockDimX: 1));

        Assert.Equal([12, 26], result);
    }

    // mutant: ManagedExecutionRewriter_MemberCopies.cs:GetDirectives `return default;`
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedRegionInsideDeclaration_RunsEveryDispose()
    {
        var result = new int[2];

        ManagedKernelRun.Run(() => ManagedMemberStopKernels.LaunchDirectiveUsingKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberStopCases.DirectiveUsing, result);
    }
}
