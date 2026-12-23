using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="ManagedMemberCopyKernels"/> on the managed path, where C# would run the user's member and
/// its operator would throw (#1073). The values are those of <see cref="ManagedMemberCopyTests"/>.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class ManagedMemberCopyManagedTests : TranspilerTestBase
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Using_ManagedDisposeWithMacro_RunsAtEveryExit()
    {
        var result = new int[ManagedMemberCopyCases.Using.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchUsingKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.Using, result);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedFieldOfVariable_IsCalledOnACopy()
    {
        var result = new int[ManagedMemberCopyCases.UsingVariable.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchUsingVariableKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.UsingVariable, result);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedBeforeBarrier_IsDisposedOnce()
    {
        var result = new int[ManagedMemberCopyCases.UsingBarrier.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchUsingBarrierKernel(result, blockDimX: 2));

        Assert.Equal(ManagedMemberCopyCases.UsingBarrier, result);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedPartialRefStructAndGenericResource_RunTheirDispose()
    {
        var result = new int[ManagedMemberCopyCases.DisposeForm.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchDisposeFormKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.DisposeForm, result);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Sort_ManagedComparisonWithMacro_OrdersKeysAndItems()
    {
        var result = new int[ManagedMemberCopyCases.Sort.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchSortKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.Sort, result);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Property_ManagedAccessorWithMacro_ComputesTheTarget()
    {
        var result = new int[ManagedMemberCopyCases.Property.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchPropertyKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.Property, result);
    }

    // mutant: ManagedMemberCopies.cs:YieldsInUsing `=> false` does not compile (CS4007)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedAroundYield_RunsItsDisposeAfterTheYield()
    {
        var result = new int[ManagedMemberCopyCases.IteratorUsing.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchIteratorUsingKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.IteratorUsing, result);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedAroundYieldOfStoppedLoop_RunsItsDispose()
    {
        var result = new int[ManagedMemberCopyCases.IteratorUsingBreak.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchIteratorUsingBreakKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.IteratorUsingBreak, result);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Getter_ManagedWithMacro_ComputesTheTarget()
    {
        var result = new int[ManagedMemberCopyCases.Getter.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchGetterKernel(result, blockDimX: 4));

        Assert.Equal(ManagedMemberCopyCases.Getter, result);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedResourceOfAnotherAssembly_RunsItsDispose()
    {
        var result = new int[ManagedMemberCopyCases.LibraryUsing.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchLibraryUsingKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.LibraryUsing, result);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Setter_ManagedWithMacro_ComputesTheTarget()
    {
        var result = new int[ManagedMemberCopyCases.Setter.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchSetterKernel(result, blockDimX: 4));

        Assert.Equal(ManagedMemberCopyCases.Setter, result);
    }

    // mutant: ManagedExecutionRewriter_ConditionalAccess.cs:VisitMemberBindingExpression returns `visited`
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ConditionalCall_ManagedFunctionWithMacro_ComputesTheTarget()
    {
        var result = new int[ManagedMemberCopyCases.ConditionalCall.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchConditionalCallKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.ConditionalCall, result);
    }

    // mutant: ManagedExecutionRewriter_MemberCopies.cs:ReadsFieldByValue without the case of the address (CS0212)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedAddressOfField_ReadsAndWritesTheVariable()
    {
        var result = new int[ManagedMemberCopyCases.UsingFieldAddress.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchUsingFieldAddressKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.UsingFieldAddress, result);
    }

    // mutant: ManagedExecutionRewriter_MemberCopies.cs:ReadsFieldByValue without the test of the buffer (CS1666)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ManagedFixedBufferReadAsPointer_WritesTheVariable()
    {
        var result = new int[ManagedMemberCopyCases.UsingFixedBuffer.Length];

        ManagedKernelRun.Run(() => ManagedMemberCopyKernels.LaunchUsingFixedBufferKernel(result, blockDimX: 1));

        Assert.Equal(ManagedMemberCopyCases.UsingFixedBuffer, result);
    }
}
