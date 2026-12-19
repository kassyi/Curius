using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A generic struct whose body creates a larger construction of a generic struct at every turn of a cycle of type
/// parameters (<c>Deep&lt;T&gt;</c> creating <c>Deep&lt;Wrap&lt;T&gt;&gt;</c>) makes an unbounded set of C++ types: CURI0126
/// at the creation, and the compiler no longer overflows its stack on it.
/// </summary>
[Category(TestCategory.Compiler)]
public class GenericInstantiationExpansionTests
{
    private const string Direct = "Diagnostics/GenericInstantiationExpansion.cu.cs";
    private const string ThroughNew = "Diagnostics/GenericInstantiationExpansionThroughNew.cu.cs";
    private const string TruthOperator = "Diagnostics/GenericTruthOperatorExpansion.cu.cs";
    private const string Limit = "Diagnostics/GenericExpansionLimit.cu.cs";
    private const string LimitInDefinitions = "Diagnostics/GenericExpansionLimitInDefinitions.cu.cs";
    private const string ManyOperators = "Diagnostics/GenericManyTruthOperators.cu.cs";

    // new Deep<Wrap<T>>(n - 1) on line 19
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_PolymorphicStructRecursion_ReportsCURI0126AtTheCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Direct, dialect);

        Assert.Equal(
            [(Analyzer, 19, 18, 19, 42)],
            diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // new G<W<W<U>>>(0) in the constructor of W on line 23
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_ExpansionThroughNewT_ReportsCURI0126InTheOtherStruct(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(ThroughNew, dialect);

        Assert.Equal(
            [(Analyzer, 23, 13, 23, 30)],
            diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // Two kernels that use the same expansion walk the same struct; its creation is reported once
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Analyze_TwoKernelsUsingTheSameExpansion_ReportOnce()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Direct, "Cuda");

        Assert.Single(diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // A finite device constructor next to a method that only host code runs and that recurses with a larger type
    // argument: the host method is not part of the device definition, so nothing is reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task Analyze_FiniteDeviceConstructorWithHostOnlyRecursion_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericInstantiationFiniteWithHostRecursion.cu.cs",
            dialect);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // A method that only host code runs closes a cycle of type parameters through the finite constructors that the device
    // definitions emit: no emitted body expands without end
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task Analyze_HostOnlyMethodClosesTheCycle_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericInstantiationHostClosedCycle.cu.cs",
            dialect);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // An operator true whose body tests a larger construction of its struct (line 15: Next(g) of TruthGrow<T>), or of a
    // struct whose operator tests it back (line 36: TruthLeft<U> in TruthRight<U>, which TruthLeft<T> tests as
    // TruthRight<TruthLayer<T>>), is reported at the condition, and the walk of the tested operators ends; two
    // constructions that a kernel tests with constant type arguments (FlatKernel) are both emitted, also when an
    // operator false that no condition tests calls a member of a larger construction (UntestedFalseKernel, line 100) or
    // names the tested struct again (FiniteChainKernel); a getter that nothing calls counts, since the definition of its
    // struct writes it (UnusedGetterKernel)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_TruthOperatorTestingALargerConstruction_ReportsCURI0126AtTheCondition(string dialect)
    {
        // mutant: FindGrownFrom does not ask for an expansive cycle (FlatKernel reported)
        // mutant: the tested operators are not checked for growth (the walk never ends)
        // mutant: FindGrownFrom looks at every truth operator of the struct (UntestedFalseKernel reported)
        // mutant: ReachedExpansion takes every member of a struct as written with it (FiniteChainKernel reported)
        // mutant: ReachedExpansion takes only the called members (UnusedGetterKernel not reported, or no end)
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TruthOperator, dialect);

        Assert.Equal(
            [(Analyzer, 15, 69, 15, 76), (Analyzer, 36, 70, 36, 102), (Analyzer, 154, 26, 154, 53)],
            diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // Expansions that the cycle checks do not see (a field read of default(...), arguments that trade places as they
    // grow, with one branch and with two) end at the limit of ConstructionLimit and are reported at the body that names
    // the larger construction; a finite chain that only an untested operator false would close is not reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_ExpansionThatNoCycleCheckSees_ReportsCURI0126AtTheLimit(string dialect)
    {
        // mutant: ConstructionLimit.IsReached returns false (the run does not end)
        // mutant: IsUnboundedExpansion does not ask ReachesExpansiveCycleFromBodies (LimitFinite reported)
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Limit, dialect);

        Assert.Equal(
            [
                (Analyzer, 20, 58, 20, 93), (Analyzer, 20, 98, 20, 99), (Analyzer, 39, 21, 39, 80),
                (Analyzer, 50, 10, 50, 65), (Analyzer, 51, 10, 51, 65), (Analyzer, 66, 18, 66, 70),
                (Analyzer, 163, 17, 163, 58), (Analyzer, 178, 17, 178, 59), (Analyzer, 189, 21, 189, 71)
            ],
            diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // The definitions and the Dispose bodies that the compiler writes name the next constructions
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_ExpansionInWrittenBodies_ReportsCURI0126(string dialect)
    {
        // mutant: no limit in UsingTranspiler.TryUseDispose (the run overflows the stack)
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(LimitInDefinitions, dialect);

        Assert.Equal(
            [
                (Analyzer, 25, 17, 25, 67), (Analyzer, 26, 17, 26, 68), (Analyzer, 33, 15, 33, 29),
                (Analyzer, 39, 15, 39, 18), (Analyzer, 50, 15, 50, 18), (Analyzer, 51, 15, 51, 18),
                (Analyzer, 86, 29, 86, 67), (Analyzer, 97, 33, 97, 72), (Analyzer, 97, 74, 97, 113),
                (Analyzer, 104, 33, 104, 66), (Analyzer, 104, 68, 104, 101), (Analyzer, 138, 26, 138, 52)
            ],
            diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // More constructions than the limit counts inside a struct, all of them written in the kernel, and one twice
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task Analyze_ManyTruthOperatorsOfFiniteTypes_ReportsNothing(string dialect)
    {
        // mutant: the interceptor passes isInStruct: true and the limit is 64
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(ManyOperators, dialect);

        Assert.Empty(diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // Dispose runs where a using statement ends: two structs that dispose a larger construction of the other close a cycle
    // of type parameters through ordinary methods, which the graph of the emitted bodies does not contain. The first
    // struct is reported, and the using that names the larger construction (the ring of three and the kernel without a
    // barrier end the same way; the finite kernel reports nothing)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_DisposeCycleOfTwoStructs_ReportsCURI0126AtTheUsing(string dialect)
    {
        // mutant: GenericExpansion.GetSuccessors does not follow the nodes of ordinary methods (the run overflows the stack)
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(DisposeExpansion, dialect);

        Assert.Equal(
            [
                (Analyzer, 9, 15, 9, 27), (Analyzer, 28, 16, 28, 19), (Analyzer, 35, 15, 35, 31),
                (Analyzer, 67, 16, 67, 19), (Analyzer, 74, 15, 74, 35), (Analyzer, 93, 16, 93, 19)
            ],
            diagnostics.Ranges(CuriusDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void RunGenerator_DisposeCycleOfTwoStructs_DoesNotCrash()
    {
        // mutant: GenericExpansion.GetSuccessors does not follow the nodes of ordinary methods (the run overflows the stack)
        var (driver, _, _) = GeneratorTestRunner.RunGenerator(RoslynTestUtility.ReadTestCase(DisposeExpansion));

        Assert.All(driver.GetRunResult().Results, static result => Assert.Null(result.Exception));
    }

    private const string DisposeExpansion = "Diagnostics/GenericDisposeExpansion.cu.cs";

    // The generator alone writes every definition that the kernels discover, also after the limit has been reported
    [Theory]
    [InlineData(Limit)]
    [InlineData(LimitInDefinitions)]
    [Scenario(TestScenario.SadPath)]
    public void RunGenerator_ExpansionPastTheLimit_Returns(string testCase)
    {
        // mutant: ConstructionLimit.RemoveReached removes only the structs past the limit (the run does not end)
        var (driver, _, _) = GeneratorTestRunner.RunGenerator(RoslynTestUtility.ReadTestCase(testCase));

        Assert.All(driver.GetRunResult().Results, static result => Assert.Null(result.Exception));
    }

    // The generator alone, without the analyzers, also returns
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void RunGenerator_PolymorphicStructRecursion_DoesNotCrash()
    {
        var source = RoslynTestUtility.ReadTestCase(Direct);

        var (driver, _, _) = GeneratorTestRunner.RunGenerator(source);

        // The run does not throw, and the generator still writes the kernel (the failure is in its text)
        var run = driver.GetRunResult();
        Assert.All(run.Results, static result => Assert.Null(result.Exception));
        Assert.NotEmpty(run.GeneratedTrees);
        Assert.Contains(
            run.GeneratedTrees,
            static tree => tree.ToString().Contains("PolyKernel", System.StringComparison.Ordinal));
    }

    // A generic device function that calls itself with a larger type argument (polymorphic recursion) ends the
    // analysis instead of overflowing its stack. The calls with explicit type arguments are not translated yet, so each
    // one is reported where it is written
    [Theory]
    [InlineData("Diagnostics/GenericDeviceFunctionPolymorphicRecursion.cu.cs", "Cpu")]
    [InlineData("Diagnostics/GenericDeviceFunctionPolymorphicRecursion.cu.cs", "Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_PolymorphicRecursionOfADeviceFunction_ReportsEachExplicitCall(string path, string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(path, dialect);

        Assert.Equal(
            [(Analyzer, 9, 70, 9, 81), (Analyzer, 15, 19, 15, 29)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "GenericName"));
    }

    // The barrier makes the call graph walks of the state machine (SuspensionAnalysis, NativeStackEligibility) read the
    // recursion too
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_PolymorphicRecursionThroughABarrier_ReportsWithoutCrashing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericDeviceFunctionPolymorphicRecursionBarrier.cu.cs",
            dialect);

        Assert.Equal(
            [(Analyzer, 12, 24, 12, 35), (Analyzer, 19, 19, 19, 29)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "GenericName"));
        Assert.Equal(
            [(Analyzer, 9, 23, 9, 28)],
            diagnostics.Ranges(CuriusDiagnostics.RecursiveDeviceFunctionBarrierProhibited.Id));
    }

    // A cycle through two definitions: Ping asks for Pong of a larger type, Pong for Ping again
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_MutualPolymorphicRecursion_ReportsEachExplicitCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericDeviceFunctionMutualPolymorphicRecursion.cu.cs",
            dialect);

        Assert.Equal(
            [(Analyzer, 9, 69, 9, 79), (Analyzer, 12, 69, 12, 76), (Analyzer, 18, 19, 18, 28)],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id, "GenericName"));
    }

    // The type arguments of the containing struct grow at each call; the one definition is compiled once
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task Analyze_PolymorphicRecursionOfAGenericStructMember_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericDeviceFunctionPolymorphicStaticMember.cu.cs",
            dialect);

        Assert.Empty(diagnostics);
    }
}
