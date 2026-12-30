namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A switch on a <c>Nullable</c> value with a barrier in a section has no translation on the CPU state machine yet. The
/// generator states CURI0003 in the native source at the governing expression; the CUDA dialect states nothing. A
/// constant-size local array that lives across a barrier is translated: its elements are a member of the frame.
/// </summary>
[Category(TestCategory.Compiler)]
public class StateMachineBarrierFormsDiagnosticsTests
{
    private const string TestCase = "Diagnostics/StateMachineBarrierForms.cu.cs";

    // The place of each failure that the generator states, as (line,column): ID, in order
    private static async Task<string[]> StatedAsync(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        return KernelDiagnostics.FindStatedFailures(run)
            .Select(static f => f.Failure[f.Failure.IndexOf('(', StringComparison.Ordinal)..])
            .Distinct()
            .Order()
            .ToArray();
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task StackArray_LivesAcrossABarrier_StatesNothingAtTheArrayCreation()
    {
        var stated = await StatedAsync("Cpu");

        // mutant: StackArrayClassifier.IsContextFieldValue always false -> the same two places are stated as CURI0001
        // The tuple array and the int array that a barrier follows, and the array declared after the barrier, are
        // translated
        Assert.DoesNotContain(stated, static place => place.StartsWith("(16,", StringComparison.Ordinal));
        Assert.DoesNotContain(stated, static place => place.StartsWith("(26,", StringComparison.Ordinal));
        Assert.DoesNotContain(stated, static place => place.StartsWith("(38,", StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task NullableSwitch_WithABarrierInASection_StatesCuri0003AtTheGoverningExpression()
    {
        var stated = await StatedAsync("Cpu");

        // mutant: BranchRewriter.VisitSwitchStatement without the Nullable check -> the dispatch compares a Nullable
        // with ==, and nothing is stated here
        // The switch that holds a barrier is stated; the same switch without a barrier (line 86), and a switch on an
        // int with a barrier (line 68), are translated
        // mutant: the type of the expression instead of the governing type -> nothing is stated for the struct that an
        // operator converts to an int? (line 105)
        Assert.Contains("(48,17): CURI0003", stated);
        Assert.Contains("(105,17): CURI0003", stated);
        Assert.DoesNotContain(stated, static place => place.StartsWith("(68,", StringComparison.Ordinal));
        Assert.DoesNotContain(stated, static place => place.StartsWith("(86,", StringComparison.Ordinal));
    }

    // The switch is reported; a using in one of its sections adds no error to that
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingWithASplit_InASwitchThatIsNotFlattened_LeavesNoErrorInTheOutput()
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");

        // mutant: UsingAcrossStates.IsFlattened true for every switch -> CURI0048 for UsingInNullableSwitch;
        // without ThrowIfMarkerInside too -> CS0103 for __curius_using_open
        Assert.DoesNotContain(run.Generator, static d => d.Id == CuriusDiagnostics.InternalCompilerError.Id);
        Assert.DoesNotContain(run.Output.GetDiagnostics(), static d => d.Id == "CS0103");
        Assert.Contains("(130,17): CURI0003", await StatedAsync("Cpu"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task BarrierForms_OnTheCudaDialect_StateNothing()
    {
        Assert.Empty(await StatedAsync("Cuda"));
    }
}
