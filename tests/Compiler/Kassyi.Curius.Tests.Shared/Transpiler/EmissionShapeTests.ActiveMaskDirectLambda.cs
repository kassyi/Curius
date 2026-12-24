namespace Kassyi.Curius.Tests.Shared.Transpiler;

public partial class EmissionShapeTests
{
    private const string DirectLambdaCases = "ActiveMaskDirectLambdaKernels";
    private const string HiddenMaskParameter = "unsigned int __curius_iteration_mask";

    // A lambda whose local is only called takes the iteration of its caller, as a local function does: the call in the loop
    // passes the keyed lanes, written read() or read.Invoke(), and the call outside passes 0
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMaskIterations_DirectLambda_TakesTheIterationOfItsCaller()
    {
        var kernel = KernelSource(Generate(DirectLambdaCases, "Cuda"), "DirectLambdaKernel");

        Assert.Contains("_read = [&](unsigned int __curius_iteration_mask)", kernel, StringComparison.Ordinal);
        Assert.Contains("__curius_same_iteration(__activemask(),__curius_iteration_mask)", kernel, StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(kernel, "_read(__curius_iteration_set(__match_any_sync(__activemask(),__curius_iteration_0)))"));
        Assert.Equal(1, CountOccurrences(kernel, "_read(0u)"));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_DirectLambdaWithParameters_TakesTheMaskLast()
    {
        var kernel = KernelSource(Generate(DirectLambdaCases, "Cuda"), "DirectLambdaParametersKernel");

        Assert.Equal(3, CountOccurrences(kernel, ", " + HiddenMaskParameter + ")"));
        Assert.Contains("[&](auto, " + HiddenMaskParameter + ")", kernel, StringComparison.Ordinal);
        Assert.Contains("_simple(1,0u)", kernel, StringComparison.Ordinal);
        Assert.Contains("_two(2,3,0u)", kernel, StringComparison.Ordinal);
        Assert.Contains("_unnamed(4,0u)", kernel, StringComparison.Ordinal);
    }

    // A callable that reaches the mask only through the call of a direct lambda takes the mask and passes it on
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_CallerOfDirectLambda_PassesItsMaskOn()
    {
        var kernel = KernelSource(Generate(DirectLambdaCases, "Cuda"), "DirectLambdaThroughCallersKernel");

        Assert.Equal(3, CountOccurrences(kernel, "[&](" + HiddenMaskParameter + ")"));
        Assert.Equal(2, CountOccurrences(kernel, "_read(__curius_iteration_mask)"));
        Assert.Contains("_Via(0u)", kernel, StringComparison.Ordinal);
        Assert.Contains("_outer(0u)", kernel, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_DirectLambdaWithoutScopedRead_TakesNoMask()
    {
        var kernel = KernelSource(Generate(DirectLambdaCases, "Cuda"), "DirectLambdaWithoutReadKernel");

        AssertHasNoHiddenMask(kernel);
        Assert.DoesNotContain("__match_any_sync", kernel, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LambdaCalledInMacroBody_TakesTheMask()
    {
        var kernel = KernelSource(Generate(DirectLambdaCases, "Cuda"), "LambdaCalledInMacroBodyKernel");

        Assert.Contains("_read = [&](" + HiddenMaskParameter + ")", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain("_read()", kernel, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LambdaHoldsClosureWithoutRead_TakesTheMask()
    {
        var kernel = KernelSource(Generate(DirectLambdaCases, "Cuda"), "LambdaHoldsClosureWithoutReadKernel");

        Assert.Contains("_read = [&](" + HiddenMaskParameter + ")", kernel, StringComparison.Ordinal);
        Assert.Contains("_read(__curius_iteration_set(", kernel, StringComparison.Ordinal);
    }

    // The body of the lambda decides, however the call that reads the mask is written in it
    [Theory]
    [InlineData("LambdaWithWrappedBodyKernel", "_inParentheses")]
    [InlineData("LambdaWithWrappedBodyKernel", "_inUnchecked")]
    [InlineData("LambdaHoldsCalledLambdaKernel", "_read")]
    [InlineData("LambdaHoldsCalledLambdaKernel", "_inner")]
    [InlineData("LambdaHoldsMacroBodyKernel", "_read")]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_ReadInTheBodyOfADirectLambda_TakesTheMask(string name, string local)
    {
        var kernel = KernelSource(Generate(DirectLambdaCases, "Cuda"), name);

        Assert.Contains(local + " = [&](" + HiddenMaskParameter + ")", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain(local + "()", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain(local + "(0u)", kernel, StringComparison.Ordinal);
    }

    // A closure that reads the mask through a local function outlives the call of the lambda that makes it: the lambda takes
    // no mask, and the closure passes 0, however the call is written in its body
    [Theory]
    [InlineData("LambdaReturnsClosureOfReaderKernel")]
    [InlineData("LambdaReturnsClosureInParenthesesKernel")]
    [InlineData("LambdaReturnsClosureInUncheckedKernel")]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LambdaReturnsClosureThatCallsAReader_TakesNoMask(string name)
    {
        var kernel = KernelSource(Generate(DirectLambdaCases, "Cuda"), name);

        Assert.Contains("_make()", kernel, StringComparison.Ordinal);
        Assert.Contains("_Via(0u)", kernel, StringComparison.Ordinal);
        Assert.DoesNotContain("_Via(__curius_iteration_mask)", kernel, StringComparison.Ordinal);
    }

    // The gaps: a lambda with a use other than a call, whose caller can run in another way than by a call, or that holds a
    // closure that reads the mask, takes no mask anywhere, so no call misses the argument and no closure reads the parameter
    // of a function that has returned
    [Theory]
    [InlineData("PassedLambdaKernel")]
    [InlineData("CopiedLambdaKernel")]
    [InlineData("ReturnedCallerOfLambdaKernel")]
    [InlineData("ConvertedCallerOfLambdaKernel")]
    [InlineData("ReturnedCallerOfCallerKernel")]
    [InlineData("ConvertedCallerOfCallerKernel")]
    [InlineData("LambdaReturnsClosureKernel")]
    [InlineData("LambdaReturnsClosureOfCallsKernel")]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_LambdaThatIsNotDirect_TakesNoMask(string name)
    {
        var kernel = KernelSource(Generate(DirectLambdaCases, "Cuda"), name);

        Assert.Contains("__activemask()", kernel, StringComparison.Ordinal);
        AssertHasNoHiddenMask(kernel);
    }

    // The CPU paths run the lanes of a warp together and count no iterations
    [Theory]
    [InlineData("Cpu")]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMaskIterations_DirectLambdaOnTheCpu_TakesNoMask(string dialect)
    {
        var generated = Generate(DirectLambdaCases, dialect);

        Assert.Contains("DirectLambdaKernel", generated, StringComparison.Ordinal);
        AssertHasNoHiddenMask(generated);
    }

    private static void AssertHasNoHiddenMask(string text)
    {
        Assert.DoesNotContain("__curius_iteration_mask", text, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_iteration_set", text, StringComparison.Ordinal);
    }
}
