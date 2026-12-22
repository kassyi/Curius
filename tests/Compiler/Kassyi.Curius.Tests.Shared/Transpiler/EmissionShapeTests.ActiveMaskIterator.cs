namespace Kassyi.Curius.Tests.Shared.Transpiler;

public partial class EmissionShapeTests
{
    private const string IteratorCases = "ActiveMaskIteratorKernels";
    private const string UniformityWriteCases = "UniformityWriteKernels";
    private const string UniformityWritePointerCases = "UniformityWritePointerKernels";
    private const string ElementCounter = "unsigned long long __curius_iteration_0 = 0ull;";

    // A foreach over a device iterator that holds a read counts its elements: one counter, one increment in the copy of the
    // body, and the read is keyed by the counter
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_ReadAfterContinueInIteratorForEach_CountsTheElements()
    {
        var kernel = KernelSource(Generate(IteratorCases, "Cuda"), "IteratorContinueKernel");

        Assert.Equal(1, CountOccurrences(kernel, ElementCounter));
        Assert.True(CountOccurrences(kernel, "++__curius_iteration_0;") == 1, kernel);
        Assert.Contains("__match_any_sync(__activemask(),__curius_iteration_0)", kernel, StringComparison.Ordinal);
        Assert.True(
            kernel.IndexOf("++__curius_iteration_0;", StringComparison.Ordinal) <
            kernel.IndexOf("__match_any_sync", StringComparison.Ordinal),
            kernel);
    }

    // A loop written in the body of the foreach has the counter of its own, and its read carries both keys
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LoopInIteratorForEachBody_KeysTheReadByBothCounters()
    {
        var kernel = KernelSource(Generate(IteratorCases, "Cuda"), "IteratorLoopKernel");

        Assert.Equal(1, CountOccurrences(kernel, ElementCounter));
        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __curius_iteration_1 = 0ull;"));
        Assert.Equal(1, CountOccurrences(kernel, "++__curius_iteration_0;"));
        Assert.Equal(1, CountOccurrences(kernel, "++__curius_iteration_1;"));
        Assert.Contains(
            "__match_any_sync(__match_any_sync(__activemask(),__curius_iteration_0),__curius_iteration_1)",
            kernel,
            StringComparison.Ordinal);
    }

    // A counted for loop in the body is keyed by a counter, because the copy of the body renames its loop variable
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_CountedForLoopInIteratorForEachBody_IsKeyedByACounter()
    {
        var kernel = KernelSource(Generate(IteratorCases, "Cuda"), "IteratorForLoopKernel");

        Assert.Equal(1, CountOccurrences(kernel, ElementCounter));
        Assert.Equal(1, CountOccurrences(kernel, "unsigned long long __curius_iteration_1 = 0ull;"));
        Assert.DoesNotContain(",(unsigned int)", kernel, StringComparison.Ordinal);
        Assert.Contains(
            "__match_any_sync(__match_any_sync(__activemask(),__curius_iteration_0),__curius_iteration_1)",
            kernel,
            StringComparison.Ordinal);
    }

    // The body is emitted once for each yield, and each copy increments the counter before it runs
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_IteratorWithTwoYields_IncrementsInEachCopy()
    {
        var kernel = KernelSource(Generate(IteratorCases, "Cuda"), "IteratorTwoYieldsKernel");

        Assert.Equal(1, CountOccurrences(kernel, ElementCounter));
        Assert.Equal(2, CountOccurrences(kernel, "++__curius_iteration_0;"));
        Assert.Equal(2, CountOccurrences(kernel, "__match_any_sync(__activemask(),__curius_iteration_0)"));
    }

    // An iterator whose trip count reads the thread index does not make the foreach uniform: the foreach counts its elements
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_IteratorWithLaneTripCount_CountsTheElements()
    {
        var kernel = KernelSource(Generate(IteratorCases, "Cuda"), "IteratorLaneTripCountKernel");

        Assert.Equal(1, CountOccurrences(kernel, ElementCounter));
        Assert.Equal(1, CountOccurrences(kernel, "++__curius_iteration_0;"));
        Assert.Contains("__match_any_sync(__activemask(),__curius_iteration_0)", kernel, StringComparison.Ordinal);
    }

    // Without a read of the mask in the body, the foreach costs nothing
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_IteratorForEachWithoutRead_DeclaresNoCounter()
    {
        var kernel = KernelSource(Generate(IteratorCases, "Cuda"), "IteratorWithoutReadKernel");

        Assert.DoesNotContain("__curius_iteration_0", kernel, StringComparison.Ordinal);
    }

    // A target captured before the conditional value branches is followed: the sum is not shared by the block. The same for
    // a write through a ref local, through a ref conditional and through a call that returns by reference, for a write in a
    // branch that only some threads take, for a read through a ref local, for a local that a pattern declares with the
    // thread index, and for a chain of ref locals that has 2^30 paths
    [Theory]
    [InlineData("ThroughConditionalKernel")]
    [InlineData("ThroughConditionalInBranchKernel")]
    [InlineData("ThroughRefLocalKernel")]
    [InlineData("ReadThroughRefLocalKernel")]
    [InlineData("ThroughRefConditionalKernel")]
    [InlineData("ThroughRefReturnKernel")]
    [InlineData("PatternDeclarationKernel")]
    [InlineData("PatternInLambdaKernel")]
    [InlineData("ThroughRefLocalChainKernel")]
    [Scenario(TestScenario.HappyPath)]
    public void UniformityWrites_ThreadVariantWrite_KeepsTheSumPerThread(string kernelName)
    {
        var kernel = KernelSource(Generate(UniformityWriteCases, "Cuda"), kernelName);

        Assert.DoesNotContain("__curius_block_reduce", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_block_rank", kernel, StringComparison.Ordinal);
    }

    // A write through a pointer is not followed to a variable: the local whose address is taken is thread-variant. The same
    // for a call that is given the address, directly or in a struct: the callee writes through it
    [Theory]
    [InlineData("ThroughPointerKernel")]
    [InlineData("ThroughPointerArgumentKernel")]
    [InlineData("ThroughPointerHolderKernel")]
    [Scenario(TestScenario.Boundary)]
    public void UniformityWrites_LocalWrittenThroughPointer_KeepsTheSumPerThread(string kernelName)
    {
        var kernel = KernelSource(Generate(UniformityWritePointerCases, "Cuda"), kernelName);

        Assert.DoesNotContain("__curius_block_reduce", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_block_rank", kernel, StringComparison.Ordinal);
    }

    // The cost guard: an address that is only read through, and calls that get values, keep the sum shared
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UniformityWrites_AddressOnlyRead_KeepsTheSumShared()
    {
        var kernel = KernelSource(Generate(UniformityWritePointerCases, "Cuda"), "ReadThroughPointerKernel");

        Assert.Contains("__curius_block_reduce", kernel, StringComparison.Ordinal);
    }

    // The cost guard: a write of a value that is the same in every thread keeps the sum shared by the block
    [Theory]
    [InlineData("UniformConditionalKernel")]
    [InlineData("UniformRefLocalKernel")]
    [InlineData("UniformRefLocalChainKernel")]
    [InlineData("UniformPatternDeclarationKernel")]
    [InlineData("UniformPatternInLambdaKernel")]
    [InlineData("UniformPatternOnLambdaParameterKernel")]
    [Scenario(TestScenario.Boundary)]
    public void UniformityWrites_UniformValue_KeepsTheSumShared(string kernelName)
    {
        var kernel = KernelSource(Generate(UniformityWriteCases, "Cuda"), kernelName);

        Assert.Contains("__curius_block_reduce", kernel, StringComparison.Ordinal);
    }
}
