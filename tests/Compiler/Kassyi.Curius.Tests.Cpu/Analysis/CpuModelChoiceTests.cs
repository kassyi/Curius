#nullable enable
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Compiler.Transpiler.Managed;

namespace Kassyi.Curius.Tests.Shared.Analysis;

// The model of a method on each CPU path, compared with the rule that the decision sites applied before one predicate
// answered for them (kept here as the oracle): any path that is not configured for stacks keeps the whole method on the
// state machine; with both on stacks, the first reason of the native path, then of the managed one
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class CpuModelChoiceTests
{
    private static readonly Lazy<Compilation> s_compilation = new(static () =>
        RoslynTestUtility.CreateCompilation(
            ReadCase("NativeStackEligibilityCases.cs"),
            ReadCase("ManagedStackCooperativeEligibilityCases.cs")));

    private static readonly Lazy<Method[]> s_methods = new(static () => FindMethods(s_compilation.Value));

    // Whether the native switch is Stack, whether the managed switch is Stack, whether the project builds the CPU paths
    public static TheoryData<bool, bool, bool> Configurations()
    {
        var data = new TheoryData<bool, bool, bool>();
        foreach (var nativeOnStack in new[] { false, true })
        {
            foreach (var managedOnStack in new[] { false, true })
            {
                data.Add(nativeOnStack, managedOnStack, true);
                data.Add(nativeOnStack, managedOnStack, false);
            }
        }

        return data;
    }

    private static CpuBarrierModels Models(bool nativeOnStack, bool managedOnStack, bool buildsCpuPaths) => new(
        nativeOnStack ? NativeBarrierModel.Stack : NativeBarrierModel.StateMachine,
        managedOnStack ? ManagedBarrierModel.Stack : ManagedBarrierModel.StateMachine,
        buildsCpuPaths);

    [Theory]
    [MemberData(nameof(Configurations))]
    [Scenario(TestScenario.Boundary)]
    public void FindStateMachineReason_EveryConfiguration_MatchesTheFormerRule(
        bool nativeOnStack,
        bool managedOnStack,
        bool buildsCpuPaths)
    {
        var models = Models(nativeOnStack, managedOnStack, buildsCpuPaths);

        foreach (var method in s_methods.Value)
        {
            Assert.Equal(
                FormerFindStateMachineReason(method, models),
                CpuModelChoice.FindStateMachineReason(method.Symbol, method.Declaration, method.Model, models,
                    CpuAnalysisStage.Source));
        }
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    [Scenario(TestScenario.Boundary)]
    public void RunsOnStacksOnEveryPath_EveryConfiguration_MatchesTheFormerRule(
        bool nativeOnStack,
        bool managedOnStack,
        bool buildsCpuPaths)
    {
        var models = Models(nativeOnStack, managedOnStack, buildsCpuPaths);
        var bothOnStacks = nativeOnStack && managedOnStack;

        Assert.Equal(bothOnStacks, CpuModelConfiguration.EveryPathConfiguredForStacks(models));
        Assert.Equal(bothOnStacks && buildsCpuPaths, CpuModelConfiguration.MayRunOnStacksOnEveryPath(models));
        foreach (var method in s_methods.Value)
        {
            // The former decision sites read: BothOnStacks && BuildsCpuPaths && no reason
            var expected = bothOnStacks && buildsCpuPaths && FormerFindStateMachineReason(method, models) is null;

            Assert.Equal(
                expected,
                CpuModelChoice.RunsOnStacksOnEveryPath(method.Symbol, method.Declaration, method.Model, models,
                    CpuAnalysisStage.Source));
        }
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    [Scenario(TestScenario.Boundary)]
    public void Decide_EveryPath_FollowsTheSwitchOfThePathThenTheEligibilityOfThePath(
        bool nativeOnStack,
        bool managedOnStack,
        bool buildsCpuPaths)
    {
        var models = Models(nativeOnStack, managedOnStack, buildsCpuPaths);

        foreach (var method in s_methods.Value)
        {
            var nativeDecision = CpuModelChoice.Decide(
                method.Symbol, method.Declaration, method.Model, models, CpuPath.Native, CpuAnalysisStage.Source);
            var managedDecision = CpuModelChoice.Decide(
                method.Symbol, method.Declaration, method.Model, models, CpuPath.Managed, CpuAnalysisStage.Source);

            AssertDecision(nativeDecision, nativeOnStack, buildsCpuPaths,
                method.NativeReason);
            AssertDecision(managedDecision, managedOnStack, buildsCpuPaths,
                method.ManagedReason);
        }
    }

    // The corpus has a method of each kind of the grid, so the checks above reach every cell of it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Corpus_EligibilityOfThePaths_HasEveryKindOfMethod()
    {
        var methods = s_methods.Value;

        Assert.Contains(methods, static m => m.IsKernel && m.NativeReason is null && m.ManagedReason is null);
        Assert.Contains(methods, static m => m.IsKernel && m.NativeReason is null && m.ManagedReason is not null);
        Assert.Contains(methods, static m => m.IsKernel && m.NativeReason is not null && m.ManagedReason is null);
        Assert.Contains(methods, static m => m.IsKernel && m.NativeReason is not null && m.ManagedReason is not null);
        Assert.Contains(methods, static m => !m.IsKernel && m.NativeReason is null && m.ManagedReason is null);
        Assert.Contains(methods, static m => !m.IsKernel && (m.NativeReason is not null || m.ManagedReason is not null));
    }

    // A path that is not configured for stacks gives the one reason of the configured state machine, which the
    // formatters of CURI0039 and CURI0041 map to their default tails; a real reason never equals it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Decide_PathConfiguredForTheStateMachine_GivesTheDefaultReasonWhateverTheMethod()
    {
        var models = new CpuBarrierModels(NativeBarrierModel.StateMachine, ManagedBarrierModel.Stack, true);

        foreach (var method in s_methods.Value)
        {
            var decision = CpuModelChoice.Decide(
                method.Symbol, method.Declaration, method.Model, models, CpuPath.Native, CpuAnalysisStage.Source);

            Assert.Equal(new CpuModelDecision(CpuModel.StateMachine, StackOnlyExecution.DefaultStateMachine), decision);
            Assert.NotEqual(StackOnlyExecution.DefaultStateMachine, method.NativeReason);
            Assert.NotEqual(StackOnlyExecution.DefaultStateMachine, method.ManagedReason);
        }
    }

    private static void AssertDecision(
        CpuModelDecision decision,
        bool pathOnStacks,
        bool buildsCpuPaths,
        StateMachineReason? eligibilityReason)
    {
        if (!pathOnStacks)
        {
            Assert.Equal(new CpuModelDecision(CpuModel.StateMachine, StackOnlyExecution.DefaultStateMachine), decision);
        }
        else if (!buildsCpuPaths || eligibilityReason is null)
        {
            Assert.Equal(new CpuModelDecision(CpuModel.Stack, null), decision);
        }
        else
        {
            Assert.Equal(new CpuModelDecision(CpuModel.StateMachine, eligibilityReason), decision);
        }
    }

    // The rule of StackOnlyExecution.FindStateMachineReason before CpuModelChoice
    private static StateMachineReason? FormerFindStateMachineReason(Method method, CpuBarrierModels models)
    {
        var bothOnStacks = models.Native == NativeBarrierModel.Stack && models.Managed == ManagedBarrierModel.Stack;
        if (!bothOnStacks)
        {
            return StackOnlyExecution.DefaultStateMachine;
        }

        if (!models.BuildsCpuPaths)
        {
            return null;
        }

        return method.NativeReason ?? method.ManagedReason;
    }

    private static Method[] FindMethods(Compilation compilation)
    {
        var methods = new List<Method>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var symbol = model.GetDeclaredSymbol(declaration);
                if (symbol is null || declaration.GetBodyNode() is null)
                {
                    continue;
                }

                var runsOnGpu = symbol.HasAttribute(KnownAttributes.GpuKernel) ||
                                symbol.HasAttribute(KnownAttributes.GpuDeviceFunction);
                if (!runsOnGpu)
                {
                    continue;
                }

                var isKernel = StackOnlyExecution.IsKernel(symbol);
                var nativeReason = StateMachineReason.ForNative(isKernel
                    ? NativeStackEligibility.Classify(symbol, declaration, model)
                    : NativeStackEligibility.ClassifyDeviceFunction(declaration, model));
                var managedReason = isKernel
                    ? ManagedStackEligibility.FindKernelReason(symbol, compilation)
                    : ManagedStackEligibility.FindFunctionReason(symbol, compilation);
                methods.Add(new Method(symbol, declaration, model, isKernel, nativeReason, managedReason));
            }
        }

        return methods.ToArray();
    }

    private static string ReadCase(string fileName) =>
        File.ReadAllText(RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Analysis", "Cases", fileName));

    private sealed record Method(
        IMethodSymbol Symbol,
        MethodDeclarationSyntax Declaration,
        SemanticModel Model,
        bool IsKernel,
        StateMachineReason? NativeReason,
        StateMachineReason? ManagedReason);
}
