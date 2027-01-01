using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// The kernels of <see cref="ManagedMemberCopyKernels"/> on the native target (CPU or CUDA), whose values the managed
/// path must reproduce (<c>ManagedMemberCopyManagedTests</c>).
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class ManagedMemberCopyTests : TranspilerTestBase
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Using_DisposeWithMacro_RunsAtEveryExit()
    {
        var result = new int[ManagedMemberCopyCases.Using.Length];

        ManagedMemberCopyKernels.LaunchUsingKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.Using, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FieldOfVariable_IsCalledOnACopy()
    {
        var result = new int[ManagedMemberCopyCases.UsingVariable.Length];

        ManagedMemberCopyKernels.LaunchUsingVariableKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.UsingVariable, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_BeforeBarrier_IsDisposedOnce()
    {
        var result = new int[ManagedMemberCopyCases.UsingBarrier.Length];

        ManagedMemberCopyKernels.LaunchUsingBarrierKernel(result, blockDimX: 2);

        Assert.Equal(ManagedMemberCopyCases.UsingBarrier, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_PartialRefStructAndGenericResource_RunTheirDispose()
    {
        var result = new int[ManagedMemberCopyCases.DisposeForm.Length];

        ManagedMemberCopyKernels.LaunchDisposeFormKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.DisposeForm, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Sort_ComparisonWithMacro_OrdersKeysAndItems()
    {
        var result = new int[ManagedMemberCopyCases.Sort.Length];

        ManagedMemberCopyKernels.LaunchSortKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.Sort, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Property_AccessorWithMacro_ComputesTheTarget()
    {
        var result = new int[ManagedMemberCopyCases.Property.Length];

        ManagedMemberCopyKernels.LaunchPropertyKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.Property, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Getter_WithMacro_ComputesTheTarget()
    {
        var result = new int[ManagedMemberCopyCases.Getter.Length];

        ManagedMemberCopyKernels.LaunchGetterKernel(result, blockDimX: 4);

        Assert.Equal(ManagedMemberCopyCases.Getter, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_ResourceOfAnotherAssembly_RunsItsDispose()
    {
        var result = new int[ManagedMemberCopyCases.LibraryUsing.Length];

        ManagedMemberCopyKernels.LaunchLibraryUsingKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.LibraryUsing, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_AroundYield_RunsItsDisposeAfterTheYield()
    {
        var result = new int[ManagedMemberCopyCases.IteratorUsing.Length];

        ManagedMemberCopyKernels.LaunchIteratorUsingKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.IteratorUsing, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_AroundYieldOfStoppedLoop_RunsItsDispose()
    {
        var result = new int[ManagedMemberCopyCases.IteratorUsingBreak.Length];

        ManagedMemberCopyKernels.LaunchIteratorUsingBreakKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.IteratorUsingBreak, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Setter_WithMacro_ComputesTheTarget()
    {
        var result = new int[ManagedMemberCopyCases.Setter.Length];

        ManagedMemberCopyKernels.LaunchSetterKernel(result, blockDimX: 4);

        Assert.Equal(ManagedMemberCopyCases.Setter, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ConditionalCall_FunctionWithMacro_ComputesTheTarget()
    {
        var result = new int[ManagedMemberCopyCases.ConditionalCall.Length];

        ManagedMemberCopyKernels.LaunchConditionalCallKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.ConditionalCall, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_FixedBufferReadAsPointer_WritesTheVariable()
    {
        var result = new int[ManagedMemberCopyCases.UsingFixedBuffer.Length];

        ManagedMemberCopyKernels.LaunchUsingFixedBufferKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.UsingFixedBuffer, result);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Using_AddressOfField_ReadsAndWritesTheVariable()
    {
        var result = new int[ManagedMemberCopyCases.UsingFieldAddress.Length];

        ManagedMemberCopyKernels.LaunchUsingFieldAddressKernel(result, blockDimX: 1);

        Assert.Equal(ManagedMemberCopyCases.UsingFieldAddress, result);
    }
}

/// <summary>
/// The expected values of <see cref="ManagedMemberCopyKernels"/>: those of the same bodies run as plain C# with an
/// operator that adds.
/// </summary>
internal static class ManagedMemberCopyCases
{
    public static readonly int[] Using = [1202, 3, 4020, 1260, 2442, 4];

    public static readonly int[] UsingVariable = [2420, 40, 1, 6];

    public static readonly int[] UsingBarrier = [1202, 1202, 1202, 1203];

    public static readonly int[] DisposeForm = [14, 8, 14, 16];

    public static readonly int[] Sort = [43210, 30241, 1234];

    public static readonly int[] Property = [52, 105];

    // (3 + t) * 2
    public static readonly int[] Getter = [6, 8, 10, 12];

    // 10 + 5
    public static readonly int[] LibraryUsing = [15];

    // Slot 0 gets the 15 of the library first and then the 1202 of the outer resource. Slot 1 gets twice 4 from the ref
    // struct last. The values are 31, 33, 7 and 6, and slot 6 sums what slot 1 holds at each of them
    public static readonly int[] IteratorUsing = [1217, 8, 2442, 4440, 4, 34376, 2960];

    public static readonly int[] IteratorUsingBreak = [1202, 20, 420, 0, 0, 31, 0];

    // t + 7, and 100 times the 17 of an object initializer
    public static readonly int[] Setter = [1707, 1708, 1709, 1710];

    // Twice 3, the default of a null, twice 3 plus 1 from Store, 3 + 1 from the generic function, and the Dispose
    public static readonly int[] ConditionalCall = [0, 6, -5, 7, 0, 4, 6];

    // 3 + 4 from the Dispose, and 3 + 4 * 10
    public static readonly int[] UsingFixedBuffer = [7, 43];

    // For each struct: 3 + V + 100 times the third inner value from the Dispose, and V + 3 * 10 + 1000 times that value.
    // V is 2 + 5 and then 1 + 5, the third inner value 4 and then 5
    public static readonly int[] UsingFieldAddress = [410, 4037, 509, 5036];
}
