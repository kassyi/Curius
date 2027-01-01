#nullable enable
using Kassyi.Curius.Compiler.Diagnostics;

namespace Kassyi.Curius.Tests.Shared.Analysis;

// The table of forms that only the state machine cannot keep: every form has a row, the CURI0062 contexts are told
// apart, and every form that a cell calls Runs names a test that exists and that a column of the cell runs
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class StateMachineOnlyFormsTests
{
    private const string Shared = "tests/Compiler/Kassyi.Curius.Tests.Shared/";

    // The test that runs each form where a cell says Runs. Given by file, class and method, as a build without both
    // stack models does not compile some of them (CURIUS_BOTH_STACKS)
    private static readonly Dictionary<StateMachineOnlyForm, TestReference> s_evidence = new()
    {
        [StateMachineOnlyForm.HeldRefStruct] = Lifted(),
        [StateMachineOnlyForm.HeldStackPointer] = Lifted(),
        [StateMachineOnlyForm.HeldRefLocal] = AutoModel("ReboundRefLocalKernel_EveryPath_GivesTheValuesOfTheCSharp"),
        [StateMachineOnlyForm.SplitPointInUnsplitStatement] =
            AutoModel("NullableSwitchKernel_EveryPath_GivesTheValuesOfTheCSharp"),
        [StateMachineOnlyForm.StackOnlyImport] = AutoModel("StackOnlyImportKernel_EveryPath_GivesTheValuesOfTheCSharp"),
        [StateMachineOnlyForm.CapturedVariableOutlivesScope] = new TestReference(
            "tests/Compiler/Kassyi.Curius.Tests.Cpu/LanguageFeatures/LambdaCaptureTests.cs",
            "LambdaCaptureTests",
            "ForeachVariableCapture_BarrierInLoop_ReadsItsOwnIteration"),
        [StateMachineOnlyForm.SuspendingCallWithByReferenceArgument] = SplitOrder(),
        [StateMachineOnlyForm.SuspendingCallInReselectedReceiverArgument] = SplitOrder(),
        [StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue] = SplitOrder(),
        [StateMachineOnlyForm.SuspendingCallAfterRefStructValue] = SplitOrder(),
        [StateMachineOnlyForm.CallOfSuspendingStructMember] = new TestReference(
            Shared + "Differential/StructMemberBarrierDifferentialTests.cs",
            "StructMemberBarrierDifferentialTests",
            "StructMemberBarrier_InEachKindOfMember_WaitsForTheBlock")
    };

    public static TheoryData<string> Forms() =>
        new(Enum.GetValues<StateMachineOnlyForm>().Select(static form => form.ToString()));

    [Theory]
    [MemberData(nameof(Forms))]
    [Scenario(TestScenario.Boundary)]
    public void Describe_EveryForm_HasARowWithItsDiagnostic(string formName)
    {
        var form = Enum.Parse<StateMachineOnlyForm>(formName);
        var info = StateMachineOnlyForms.Describe(form);
        var contextual = info.DiagnosticId == CuriusDiagnostics.SuspendingCallInUnsupportedContext.Id;

        Assert.StartsWith("CURI", info.DiagnosticId, StringComparison.Ordinal);
        Assert.Equal(contextual, info.Context is not null);
        if (contextual)
        {
            Assert.Equal(info.Context, StateMachineOnlyForms.ContextOf(form));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => StateMachineOnlyForms.ContextOf(form));
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Describe_ContextsOfCuri0062_AreToldApartByTheirText()
    {
        var contexts = Enum.GetValues<StateMachineOnlyForm>()
            .Select(static form => StateMachineOnlyForms.Describe(form).Context)
            .OfType<string>()
            .ToArray();

        Assert.NotEmpty(contexts);
        Assert.Equal(contexts.Length, contexts.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(Forms))]
    [Scenario(TestScenario.Boundary)]
    public void Describe_FormWithARunsCell_NamesATestThatExists(string formName)
    {
        var form = Enum.Parse<StateMachineOnlyForm>(formName);
        var info = StateMachineOnlyForms.Describe(form);
        var runs = Enum.GetValues<FormColumn>().Any(column => info.Support(column) == FormSupport.Runs);

        var named = s_evidence.TryGetValue(form, out var evidence);

        Assert.Equal(runs, named);
        if (evidence is not null)
        {
            Assert.True(TestExists(evidence), $"{evidence} is not a test method of its file");
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Describe_UnknownColumn_Throws()
    {
        var info = StateMachineOnlyForms.Describe(StateMachineOnlyForm.HeldRefStruct);

        Assert.Throws<ArgumentOutOfRangeException>(() => info.Support((FormColumn)99));
    }

    // The member that is not in the lookup throws at once rather than passing as a form with no diagnostic
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Describe_NumberThatIsNoForm_Throws()
    {
        Assert.ThrowsAny<InvalidOperationException>(() => StateMachineOnlyForms.Describe((StateMachineOnlyForm)999));
    }

    private static TestReference Lifted() => new(
        Shared + "Differential/StackLiftedLocalsDifferentialTests.cs",
        "StackLiftedLocalsDifferentialTests",
        "LocalKeptAcrossBarrier_EveryPath_GivesTheValuesOfTheCSharp");

    private static TestReference AutoModel(string method) => new(
        "tests/Compiler/Kassyi.Curius.Tests.Cpu/Runtime/AutoCpuModelTests.cs", "AutoCpuModelTests", method);

    private static TestReference SplitOrder() => new(
        Shared + "Differential/SplitOperandOrderStackDifferentialTests.cs",
        "SplitOperandOrderStackDifferentialTests",
        "Kernel_ReferenceOrSpanBeforeASplit_IsEvaluatedBeforeTheOperandsAfterIt");

    // Whether the file declares the class with a test method of that name. Compiled with CURIUS_BOTH_STACKS, as the
    // tests of the stack models are compiled only when both models are Stack
    private static bool TestExists(TestReference reference)
    {
        var path = RepositoryPaths.Combine(reference.File);
        var compilation = RoslynTestUtility.CreateCompilationAt(path, File.ReadAllText(path), ["CURIUS_BOTH_STACKS"]);
        var tree = compilation.SyntaxTrees.Single(t => t.FilePath == path);
        var model = compilation.GetSemanticModel(tree);
        return tree.GetRoot().DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Select(c => model.GetDeclaredSymbol(c))
            .OfType<INamedTypeSymbol>()
            .Where(type => type.Name == reference.Class)
            .SelectMany(type => type.GetMembers(reference.Method).OfType<IMethodSymbol>())
            .Any(static method => method.GetAttributes().Any(static a => IsTestAttribute(a.AttributeClass)));
    }

    // A test attribute of xUnit. Matched by name: the file is compiled alone, without the global usings and package
    // references of its project, so the attribute may not bind to its type
    private static bool IsTestAttribute(INamedTypeSymbol? type) =>
        type?.Name is "Fact" or "Theory" or "SkippableFact" or "SkippableTheory" or "FactAttribute" or
            "TheoryAttribute" or "SkippableFactAttribute" or "SkippableTheoryAttribute";

    private sealed record TestReference(string File, string Class, string Method);
}
