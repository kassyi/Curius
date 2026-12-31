#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Instantiation;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Statements;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;
using static Kassyi.Curius.Tests.Cpu.Backends.Cpp.IrSplitPolicyTests;

namespace Kassyi.Curius.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ of a kernel written for the native stack model from the IR (<see cref="MethodEmissionPlan.GetIrBodyFor"/>)
/// against the C++ the syntax route writes: the text and every side output are the same for each kernel that takes the
/// IR route, and a kernel that does not take it, or a dialect that has no IR route for kernels, is written as before.
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class IrCppStackRouteTests(ITestOutputHelper output)
{
    private const string NewInputFile = "IrCppStackKernels.cs";

    internal const string StackPopulationCases = "Ir/IrCppStackPopulationCases.cs";

    private static readonly CppBodyProfile s_stack = CppBodyProfile.For(new StackCppDialect());
    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());
    private static readonly CppBodyProfile s_cuda = CppBodyProfile.For(new CuriusCudaDialect());

    private static readonly Lazy<StackCorpus> s_corpus = new(ScanCorpus);
    private static readonly Lazy<StackFormCorpus> s_stackForms = new(ScanStackForms);

    /// <summary>The kernels of the input whose parameters are read by reference or by value.</summary>
    private static readonly string[] s_parameterKernels =
    [
        "StackInByAddress", "StackInByValue", "StackRefReadonlyByAddress", "StackRefScalarRead",
        "StackRefArrayByValue", "StackRefArrayReads", "StackInStructByAddressField", "StackInStructByValueField",
        "StackInArrayElement", "StackBarrierByAddress"
    ];

    /// <summary>The kernels of the input that the stack route writes from the IR.</summary>
    public static TheoryData<string> TargetKernels { get; } =
    [
        .. BarrierOnlyKernels.Select(static kernel => kernel.Name), .. OperatorKernels, .. s_parameterKernels,
        "StackBarrierExpressionBody"
    ];

    /// <summary>
    /// The suspending device functions of the input whose stack form the stack route writes from the IR.
    /// </summary>
    public static TheoryData<string> StackForms { get; } =
    [
        "StackCallee", "StackCalleeNoArguments", "StackFormResult", "StackFormInParameter", "StackFormEarlyReturn",
        "StackFormExpressionBody"
    ];

    [Theory]
    [MemberData(nameof(TargetKernels))]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_StackKernels_BothFormsAreByteIdenticalToTheLegacyRoute(string name)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);

        // The native stack form
        var stack = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(), isKernel: true);
        Assert.True(stack.Ir.UsedIr, name + " did not take the IR route");
        Assert.False(stack.Legacy.UsedIr, name);
        Assert.True(PlanWithIr(compilation, method, isKernel: true).UsesIr(s_stack), name);
        Assert.True(stack.Legacy.Source == stack.Ir.Source,
            $"{name}\n--- syntax route\n{stack.Legacy.Source}\n--- IR route\n{stack.Ir.Source}");

        // The state machine form is the other one that a kernel is written in; it never takes the IR route
        var plain = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect(), isKernel: true);
        Assert.False(plain.Ir.UsedIr, name);
        Assert.False(PlanWithIr(compilation, method, isKernel: true).UsesIr(s_plain), name);
        Assert.True(plain.Legacy.Source == plain.Ir.Source,
            $"{name}\n--- syntax route\n{plain.Legacy.Source}\n--- IR route\n{plain.Ir.Source}");
    }

    // The read of each parameter is written out, so that a rule shared by both routes cannot make both wrong at once:
    // an in parameter beside an array is passed by address, a lone one by value, a ref scalar is a pointer, and an
    // array passed by in, or by a ref that the kernel never assigns, is a value
    [Theory]
    [InlineData("StackInByAddress", "= (*__curius_id_0_n);", true)]
    [InlineData("StackBarrierByAddress", "=(*__curius_id_0_n);", true)]
    [InlineData("StackInByValue", "= __curius_id_0_n;", false)]
    [InlineData("StackRefReadonlyByAddress", "(*__curius_id_0_n)", true)]
    [InlineData("StackRefScalarRead", "= (*__curius_id_0_r);", true)]
    [InlineData("StackRefArrayByValue", "= __curius_id_0_a;", false)]
    [InlineData("StackRefArrayReads", "= __curius_array_at(__curius_id_0_a, 0, ", false)]
    [InlineData("StackInStructByAddressField", "((*__curius_id_0_s).", true)]
    [InlineData("StackInStructByValueField", "= __curius_id_0_s.", false)]
    [InlineData("StackInArrayElement", "= __curius_array_at(__curius_id_0_a, 1, ", false)]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_StackKernelParameters_ReadAsTheLegacyRoute(string name, string read, bool pointer)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);

        var comparison = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(), isKernel: true);

        Assert.True(comparison.Ir.UsedIr, name + " did not take the IR route");
        Assert.True(comparison.Legacy.Source == comparison.Ir.Source,
            $"{name}\n--- syntax route\n{comparison.Legacy.Source}\n--- IR route\n{comparison.Ir.Source}");
        AssertSameSideOutputs(comparison, name);
        Assert.True(comparison.Ir.Source.Contains(read, StringComparison.Ordinal),
            $"{name} does not read \"{read}\"\n{comparison.Ir.Source}");
        Assert.Equal(pointer, comparison.Ir.Source.Contains("(*__curius_id_0_", StringComparison.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_CorpusStackKernels_AreByteIdenticalToTheLegacyStackRoute()
    {
        var taken = s_corpus.Value.Kernels;
        Assert.NotEmpty(taken);
        var others = taken.Count(static kernel => !kernel.InNewInput);
        output.WriteLine($"Kernels of the corpus that the stack route writes from the IR: {taken.Count}, " +
                         $"outside the input of this test class: {others}, kernels in the corpus: {s_corpus.Value.Total}");

        var withSites = taken.Count(static kernel => kernel.HasErrorSites);
        output.WriteLine($"Kernels with entries in the error site table: {withSites}");
        Assert.Empty(taken
            .Where(static kernel => kernel.Difference is not null)
            .Select(static kernel => kernel.Where + kernel.Difference));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_CorpusStackForms_AreByteIdenticalToTheLegacyStackRoute()
    {
        var taken = s_stackForms.Value.Forms;
        Assert.NotEmpty(taken);
        var others = taken.Count(static function => !function.InNewInput);
        output.WriteLine($"Stack forms of the corpus that the stack route writes from the IR: {taken.Count}, " +
                         $"outside the input of this test class: {others}, " +
                         $"GPU functions in the corpus: {s_stackForms.Value.Total}");

        Assert.Empty(taken
            .Where(static function => function.Difference is not null)
            .Select(static function => function.Where + function.Difference));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Eligibility_EligibleStackKernels_SplitOnlyAtBarrierStatements()
    {
        var taken = s_corpus.Value.Kernels;
        Assert.True(taken.Count >= BarrierOnlyKernels.Length, $"Only {taken.Count} kernels take the stack route.");

        IEnumerable<(string Where, (int Splits, int Statements) Count)> counted =
        [
            .. taken.Select(static kernel => (kernel.Where, (kernel.Splits, kernel.Statements))),
            .. s_stackForms.Value.Forms.Select(static form => (form.Where, (form.Splits, form.Statements)))
        ];
        foreach (var (where, (splits, statements)) in counted)
        {
            Assert.True(splits >= 1, where + ": no split call");
            Assert.True(splits == statements, $"{where}: {splits} split calls, {statements} barrier statements");
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_StackKernelsWithAnObstacle_StayOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackNoBarrier");
        var plan = PlanWithIr(compilation, method, isKernel: true);

        Assert.Equal(NativeStackObstacle.NoBlockBarrier,
            NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel));
        AssertStaysOnTheLegacyRoute(compilation, method, in plan);
    }

    [Theory]
    [InlineData("StackBarrierInCallee", true)]
    [InlineData("StackBarrierThenSuspendingCall", true)]
    [InlineData("StackBarrierThenShuffle", false)]
    [InlineData("StackShuffleOnly", false)]
    [Scenario(TestScenario.SadPath)]
    public void Generate_StackKernelsWithOtherSplits_StayOnTheLegacyRoute(string name, bool classifiesAsStackKernel)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);
        var plan = PlanWithIr(compilation, method, isKernel: true);

        var obstacle = NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel);
        output.WriteLine($"{name}: Classify {obstacle}");
        if (classifiesAsStackKernel)
        {
            Assert.Equal(NativeStackObstacle.None, obstacle);
        }

        // The kernel may be in the population of the route, and the scan of its body still stops it
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var lowered = IrBodyLowering.TryLower(front, s_stack, CancellationToken.None);
        output.WriteLine($"{name}: lowering {lowered.Reason} {lowered.Detail}");
        Assert.Equal(IrBodyIneligibility.SplitCall, lowered.Reason);
        AssertStaysOnTheLegacyRoute(compilation, method, in plan, checksPopulation: false);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_KernelThatReachesActiveMask_StaysOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierActiveMask");
        var plan = PlanWithIr(compilation, method, isKernel: true);

        output.WriteLine("StackBarrierActiveMask: Classify " +
                         NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel));
        Assert.False(plan.WritesDeclaredBody(s_stack));
        AssertStaysOnTheLegacyRoute(compilation, method, in plan);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_ExpressionBodiedKernel_IsByteIdenticalToTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierExpressionBody");
        var plan = PlanWithIr(compilation, method, isKernel: true);

        Assert.Null(plan.Declaration.Body);
        Assert.Equal(NativeStackObstacle.None,
            NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel));
        var comparison = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(), isKernel: true);
        Assert.True(comparison.Ir.UsedIr);
        Assert.True(comparison.Legacy.Source == comparison.Ir.Source,
            $"--- syntax route\n{comparison.Legacy.Source}\n--- IR route\n{comparison.Ir.Source}");
        AssertSameSideOutputs(comparison, method.Name);
    }

    // A kernel with a by-address in parameter is in the population; the write to a property in its body stops the scan
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Generate_KernelWithAByAddressParameterAndAnUnspelledStatement_StaysOnTheLegacyRoute()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierPropertyWrite");
        var plan = PlanWithIr(compilation, method, isKernel: true);

        Assert.True(plan.TwoFormsPlan.HasTwoForms);
        Assert.Equal(NativeStackObstacle.None,
            NativeStackEligibility.Classify(method, plan.Declaration, plan.SemanticModel));
        Assert.True(plan.IsInIrPopulation(s_stack));
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var lowered = IrBodyLowering.TryLower(front, s_stack, CancellationToken.None);
        output.WriteLine($"StackBarrierPropertyWrite: lowering {lowered.Reason} {lowered.Detail}");
        Assert.Equal(IrBodyIneligibility.UnsupportedForm, lowered.Reason);
        AssertStaysOnTheLegacyRoute(compilation, method, in plan, checksPopulation: false);
    }

    [Theory]
    [MemberData(nameof(StackForms))]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_StackForms_AreByteIdenticalToTheLegacyRoute(string name)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);
        var legacyPlan = PlanWithoutIr(compilation, method, isKernel: false);
        var irPlan = PlanWithIr(compilation, method, isKernel: false);

        Assert.Equal(MethodEmissionKind.SuspendingDeviceFunction, irPlan.Kind);
        Assert.True(irPlan.UsesIr(s_stack), name);
        var legacySignature = MethodTranspiler.GenerateCudaSignature(in legacyPlan, static _ => { },
            new StackCppDialect());
        var irSignature = MethodTranspiler.GenerateCudaSignature(in irPlan, static _ => { }, new StackCppDialect());
        Assert.Equal(legacySignature, irSignature);

        // TranslateDeviceStackForm gives the stack form no error site table
        var stack = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(), withErrorSiteTable: false);
        Assert.True(stack.Ir.UsedIr, name + " did not take the IR route");
        Assert.True(stack.Legacy.Source == stack.Ir.Source,
            $"{name}\n--- syntax route\n{stack.Legacy.Source}\n--- IR route\n{stack.Ir.Source}");
        AssertSameSideOutputs(stack, name);

        // The state machine form of the same function never takes the IR route
        var plain = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect(),
            withErrorSiteTable: false);
        Assert.False(plain.Ir.UsedIr, name);
        Assert.True(plain.Legacy.Source == plain.Ir.Source,
            $"{name}\n--- syntax route\n{plain.Legacy.Source}\n--- IR route\n{plain.Ir.Source}");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void IsInIrPopulation_SuspendingDeviceFunctionWithAnObstacle_IsNotInTheStackPopulation()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackFormCaseNaN");
        var plan = PlanWithIr(compilation, method, isKernel: false);

        Assert.Equal(MethodEmissionKind.SuspendingDeviceFunction, plan.Kind);
        Assert.Equal(NativeStackObstacle.CaseValueWithoutLabel,
            NativeStackEligibility.ClassifyDeviceFunction(plan.Declaration, plan.SemanticModel));
        Assert.False(plan.IsInIrPopulation(s_stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsInIrPopulation_NonSuspendingDeviceFunction_IsNotInTheStackPopulation()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierOnlyTwin");
        var plan = PlanWithIr(compilation, method, isKernel: false);

        Assert.Equal(MethodEmissionKind.DeviceFunction, plan.Kind);
        Assert.False(plan.IsInIrPopulation(s_stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsInIrPopulation_PlanWhoseKindAndAttributeDisagree_IsNotInTheStackPopulation()
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var kernel = IrTestCases.FindMethod(compilation, StackKernelType, "StackBarrierOnly");
        var function = IrTestCases.FindMethod(compilation, StackKernelType, "StackCalleeNoArguments");

        var kernelAsFunction = PlanWithIr(compilation, kernel, isKernel: false);
        var functionAsKernel = PlanWithIr(compilation, function, isKernel: true);

        Assert.False(kernelAsFunction.IsInIrPopulation(s_stack));
        Assert.False(functionAsKernel.IsInIrPopulation(s_stack));
    }

    // A kernel planned as a function is a suspending device function only when the splitting analysis reads its body,
    // which it does for a method that is also a device function; a plain kernel planned so is a DeviceFunction
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsInIrPopulation_SuspendingKernelPlannedAsFunction_IsNotInTheStackPopulation()
    {
        var compilation = IrTestCases.Compile(StackPopulationCases);
        var method = IrTestCases.FindMethod(compilation, "IrCppCases.StackPopulation", "Both");
        var plan = PlanWithIr(compilation, method, isKernel: false);

        Assert.Equal(MethodEmissionKind.SuspendingDeviceFunction, plan.Kind);
        Assert.True(plan.IsGpuKernelEntry);
        Assert.Equal(NativeStackObstacle.None,
            NativeStackEligibility.ClassifyDeviceFunction(plan.Declaration, plan.SemanticModel));
        Assert.False(plan.IsInIrPopulation(s_stack));
    }

    [Theory]
    [MemberData(nameof(TargetKernels))]
    [Scenario(TestScenario.SadPath)]
    public void Generate_OtherDialects_KeepKernelsOnTheLegacyRoute(string name)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);

        var plan = PlanWithIr(compilation, method, isKernel: true, IrRouteRequest.Native | IrRouteRequest.Cuda);

        Assert.False(plan.IsInIrPopulation(s_plain), name);
        Assert.False(plan.IsInIrPopulation(s_cuda), name);
        Assert.False(plan.UsesIr(s_plain), name);
        Assert.False(plan.UsesIr(s_cuda), name);
    }

    [Theory]
    [MemberData(nameof(TargetKernels))]
    [Scenario(TestScenario.HappyPath)]
    public void Generate_SideOutputs_MatchTheLegacyStackRoute(string name)
    {
        var compilation = IrTestCases.Compile(StackKernelCases);
        var method = IrTestCases.FindMethod(compilation, StackKernelType, name);

        var comparison = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(), isKernel: true);

        Assert.True(comparison.Ir.UsedIr, name);
        AssertSameSideOutputs(comparison, name);
    }

    private static void AssertStaysOnTheLegacyRoute(Compilation compilation, IMethodSymbol method,
        in MethodEmissionPlan plan, bool checksPopulation = true)
    {
        if (checksPopulation)
        {
            Assert.False(plan.IsInIrPopulation(s_stack), method.Name);
        }

        Assert.False(plan.UsesIr(s_stack), method.Name);
        var comparison = IrCppRouteComparer.Compare(compilation, method, new StackCppDialect(), isKernel: true);
        Assert.False(comparison.Ir.UsedIr, method.Name);
        Assert.True(comparison.Legacy.Source == comparison.Ir.Source,
            $"{method.Name}\n--- syntax route\n{comparison.Legacy.Source}\n--- IR route\n{comparison.Ir.Source}");
    }

    private static bool SameSideOutputs(IrRouteComparison comparison) =>
        comparison.Legacy.Includes.SequenceEqual(comparison.Ir.Includes) &&
        comparison.Legacy.ErrorSites.SequenceEqual(comparison.Ir.ErrorSites) &&
        comparison.Legacy.ThrowSites.SequenceEqual(comparison.Ir.ThrowSites) &&
        comparison.Legacy.StructDefinitions.SequenceEqual(comparison.Ir.StructDefinitions) &&
        comparison.Legacy.Failures.SequenceEqual(comparison.Ir.Failures);

    private static void AssertSameSideOutputs(IrRouteComparison comparison, string method)
    {
        Assert.True(comparison.Legacy.Includes.SequenceEqual(comparison.Ir.Includes), method + ": includes");
        Assert.True(comparison.Legacy.ErrorSites.SequenceEqual(comparison.Ir.ErrorSites), method + ": error sites");
        Assert.True(comparison.Legacy.ThrowSites.SequenceEqual(comparison.Ir.ThrowSites), method + ": throw sites");
        Assert.True(comparison.Legacy.StructDefinitions.SequenceEqual(comparison.Ir.StructDefinitions),
            method + ": struct definitions");
        Assert.True(comparison.Legacy.Failures.SequenceEqual(comparison.Ir.Failures), method + ": failures");
    }

    private static MethodEmissionPlan PlanWithIr(Compilation compilation, IMethodSymbol method, bool isKernel,
        IrRouteRequest request = IrRouteRequest.Native)
    {
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        using (IrCppRouteComparer.AskForIr(request))
        {
            return MethodEmissionPlan.Create(declaration, model, isKernel);
        }
    }

    private static MethodEmissionPlan PlanWithoutIr(Compilation compilation, IMethodSymbol method, bool isKernel)
    {
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        return MethodEmissionPlan.Create(declaration, model, isKernel);
    }

    // The split calls of the body the stack route lowers, and how many of them are bare barrier statements
    private static (int Splits, int Statements) SplitsOf(IMethodSymbol method, Compilation compilation)
    {
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var result = IrBodyLowering.TryLower(front, s_stack, CancellationToken.None);
        var body = Assert.IsType<IrBody>(result.Body);

        var splits = 0;
        var statements = 0;
        foreach (var node in IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body))
        {
            if (node is IrCall { Classification.Split.IsSplit: true })
            {
                splits++;
            }

            if (node is IrExpressionStatement { Expression: IrCall { Classification.Split.IsSplit: true } call } &&
                IrInPlaceBarrier.IsBare(call))
            {
                statements++;
            }
        }

        return (splits, statements);
    }

    // The stack forms of the GPU functions of every input of the corpus that the stack route writes from the IR, each
    // compared and counted while its compilation is at hand, so that the scan holds no compilation afterwards
    private static StackFormCorpus ScanStackForms()
    {
        var taken = new ConcurrentBag<StackFormResult>();
        var total = 0;
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is not { } symbol || !declaration.HasBody() ||
                        !GpuExecutionSpace.IsGpuFunction(symbol) || symbol.HasAttribute(KnownAttributes.GpuKernel) ||
                        GenericDefinitions.IsLeftOut(symbol, compilation))
                    {
                        continue;
                    }

                    Interlocked.Increment(ref total);
                    MethodEmissionPlan plan;
                    using (IrCppRouteComparer.AskForIr(IrRouteRequest.Native))
                    {
                        plan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
                    }

                    if (!plan.UsesIr(s_stack))
                    {
                        continue;
                    }

                    // TranslateDeviceStackForm gives the stack form no error site table
                    var comparison = IrCppRouteComparer.Compare(compilation, symbol, new StackCppDialect(),
                        withErrorSiteTable: false);
                    var (splits, statements) = SplitsOf(symbol, compilation);
                    taken.Add(new StackFormResult(IrCoverageInputs.Where(tree, symbol),
                        tree.FilePath.EndsWith(NewInputFile, StringComparison.Ordinal), DifferenceOf(comparison),
                        splits, statements));
                }
            }
        }, everyKernelFile: true);
        return new StackFormCorpus([.. taken.OrderBy(static form => form.Where, StringComparer.Ordinal)], total);
    }

    // The kernels of every input of the corpus that the stack route writes from the IR, compared and counted as in
    // ScanStackForms, so that this scan holds no compilation either
    private static StackCorpus ScanCorpus()
    {
        var taken = new ConcurrentBag<StackKernel>();
        var total = 0;
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is not { } symbol ||
                        !symbol.HasAttribute(KnownAttributes.GpuKernel) || !declaration.HasBody() ||
                        GenericDefinitions.IsLeftOut(symbol, compilation))
                    {
                        continue;
                    }

                    Interlocked.Increment(ref total);
                    MethodEmissionPlan plan;
                    using (IrCppRouteComparer.AskForIr(IrRouteRequest.Native))
                    {
                        plan = MethodEmissionPlan.Create(declaration, model, isKernel: true);
                    }

                    if (!plan.UsesIr(s_stack))
                    {
                        continue;
                    }

                    var comparison = IrCppRouteComparer.Compare(compilation, symbol, new StackCppDialect(),
                        isKernel: true);
                    var (splits, statements) = SplitsOf(symbol, compilation);
                    taken.Add(new StackKernel(IrCoverageInputs.Where(tree, symbol),
                        tree.FilePath.EndsWith(NewInputFile, StringComparison.Ordinal), DifferenceOf(comparison),
                        comparison.Ir.ErrorSites.Length > 0, splits, statements));
                }
            }
        }, everyKernelFile: true);
        return new StackCorpus([.. taken.OrderBy(static kernel => kernel.Where, StringComparer.Ordinal)], total);
    }

    // Null when the IR route writes what the syntax route writes, else what to say after the name of the method
    private static string? DifferenceOf(IrRouteComparison comparison) =>
        !comparison.Ir.UsedIr ? " (the IR route did not run)"
        : comparison.Legacy.Source != comparison.Ir.Source || !SameSideOutputs(comparison) ? ""
        : null;

    // A kernel of the corpus: null as the difference when it is written as the syntax route writes it
    private sealed record StackKernel(string Where, bool InNewInput, string? Difference, bool HasErrorSites, int Splits,
        int Statements);

    private sealed record StackCorpus(IReadOnlyList<StackKernel> Kernels, int Total);

    // A stack form of the corpus: null as the difference when it is written as the syntax route writes it
    private sealed record StackFormResult(string Where, bool InNewInput, string? Difference, int Splits,
        int Statements);

    private sealed record StackFormCorpus(IReadOnlyList<StackFormResult> Forms, int Total);
}
