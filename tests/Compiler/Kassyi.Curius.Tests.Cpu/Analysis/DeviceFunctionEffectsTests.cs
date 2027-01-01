#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analysis;

/// <summary>
/// Verifies what <see cref="DeviceFunctionEffects"/> says a call of a function may write (#608): nothing, its ref / out
/// arguments, or memory.
/// </summary>
[Category(TestCategory.Compiler)]
public class DeviceFunctionEffectsTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analysis/DeviceFunctionEffectCases.cs")
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Square")]
    [InlineData("LocalsOnly")]
    [InlineData("CallsNone")]
    [InlineData("ReadsMemory")]
    [InlineData("LambdaLocal")]
    [InlineData("InitializerOnly")]
    [InlineData("QuietUsing")]
    [InlineData("CloseByExpression")]
    [InlineData("GetterRead")]
    [InlineData("ExtensionOnLocal")]
    [InlineData("CapturedParameter")]
    [InlineData("CollectionExpressionAddOnLocal")]
    public void Classify_WritesOnlyOwnLocals_IsNone(string name) =>
        Assert.Equal(DeviceFunctionEffect.None, Classify("EffectCases.Effects", name));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Increment")]
    [InlineData("WriteOut")]
    [InlineData("BumpField")]
    [InlineData("ForwardsRef")]
    [InlineData("CarryIntrinsic")]
    [InlineData("ExtensionWrite")]
    public void Classify_WritesThroughRefParameters_IsRefParameters(string name) =>
        Assert.Equal(DeviceFunctionEffect.RefParameters, Classify("EffectCases.Effects", name));

    // mutant: DeviceFunctionOperationWrites without RefBindings.IsRebound (WriteBoundElement is RefParameters)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("WriteElement")]
    [InlineData("WriteBoundElement")]
    [InlineData("WriteStatic")]
    [InlineData("UsesSharedMemory")]
    [InlineData("Barrier")]
    [InlineData("Atomic")]
    [InlineData("CallsMemory")]
    [InlineData("ForwardsElement")]
    [InlineData("LoggingUsing")]
    [InlineData("SetterWrite")]
    [InlineData("PropertyIncrement")]
    [InlineData("PropertyPrefixDecrement")]
    [InlineData("ConversionWrite")]
    [InlineData("CollectionExpressionAddWritingMemory")]
    [InlineData("CollectionInitializerAddWritingMemory")]
    public void Classify_WritesMemory_IsMemory(string name) =>
        Assert.Equal(DeviceFunctionEffect.Memory, Classify("EffectCases.Effects", name));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Ping")]
    [InlineData("Pong")]
    public void Classify_CallCycle_IsMemory(string name) =>
        Assert.Equal(DeviceFunctionEffect.Memory, Classify("EffectCases.Effects", name));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Classify_StructMembers_FollowTheirReceiver()
    {
        Assert.Equal(DeviceFunctionEffect.None, ClassifyConstructor("EffectCases.Counter"));
        Assert.Equal(DeviceFunctionEffect.RefParameters, Classify("EffectCases.Counter", "Increment"));
        Assert.Equal(DeviceFunctionEffect.None, Classify("EffectCases.Counter", "Peek"));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Classify_PrimaryConstructor_IncludesMemberInitializers()
    {
        Assert.Equal(DeviceFunctionEffect.None, ClassifyConstructor("EffectCases.Seeded"));
        Assert.Equal(DeviceFunctionEffect.Memory, ClassifyConstructor("EffectCases.InitializerWrites"));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Classify_LocalFunction_WritesToACapturedParameterAreMemory()
    {
        Assert.Equal(DeviceFunctionEffect.None, ClassifyLocalFunction("BumpOwn"));
        Assert.Equal(DeviceFunctionEffect.Memory, ClassifyLocalFunction("BumpCaptured"));
    }

    // A local function declared next to the one that calls it is not part of the body that is walked: what it writes
    // is what the caller writes, and a captured local of the function around them is memory
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ClassifyLocalFunction_CallsSiblingThatWritesCapturedLocal_WritesMemory()
    {
        // mutant: restoring "if (callee.MethodKind == MethodKind.LocalFunction) return None" in ClassifyCall
        Assert.Equal(DeviceFunctionEffect.Memory, ClassifyLocalFunction("WriteCaptured"));
        Assert.Equal(DeviceFunctionEffect.Memory, ClassifyLocalFunction("CallsSibling"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ClassifyLocalFunction_CallsSiblingWritingThroughRefOfCapturedLocal_WritesMemory() =>
        // mutant: restoring the local function shortcut of ClassifyCall
        Assert.Equal(DeviceFunctionEffect.Memory, ClassifyLocalFunction("CallsSetThrough"));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ClassifyLocalFunction_CallsNestedLocalFunction_StaysNone() =>
        // mutant: IsDeclaredIn(callee.OriginalDefinition, body) replaced by false in ClassifyCall
        Assert.Equal(DeviceFunctionEffect.None, ClassifyLocalFunction("OwnsNested"));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("CallsReader")]
    [InlineData("CallsStore")]
    public void ClassifyLocalFunction_CallsSiblingThatWritesNothingVisible_StaysNone(string name) =>
        Assert.Equal(DeviceFunctionEffect.None, ClassifyLocalFunction(name));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ClassifyLocalFunction_SelfRecursiveWritingNothing_StaysNone() =>
        // mutant: removing the self-call rule of ClassifyCall, so that the call cycle of one gives Memory
        Assert.Equal(DeviceFunctionEffect.None, ClassifyLocalFunction("CountDown"));

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ClassifyLocalFunction_SelfRecursivePassingCapturedByRef_WritesMemory() =>
        // mutant: the self-call rule returning None instead of RefParameters
        Assert.Equal(DeviceFunctionEffect.Memory, ClassifyLocalFunction("PassesCaptured"));

    // The self-call rule covers the call edge only: the walk of the body still sees the write of the captured local,
    // before or after the call
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("WritesFirst")]
    [InlineData("WritesAfter")]
    public void ClassifyLocalFunction_SelfRecursiveWritingCapturedLocal_WritesMemory(string name) =>
        // mutant: ClassifyBodies returning RefParameters at a node that calls the function itself
        Assert.Equal(DeviceFunctionEffect.Memory, ClassifyLocalFunction(name));

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("AnswersEven")]
    [InlineData("AnswersOdd")]
    [InlineData("PingLocal")]
    [InlineData("PongLocal")]
    public void ClassifyLocalFunction_MutuallyRecursiveSiblings_WritesMemory(string name) =>
        // mutant: the self-call rule widened to a callee that is being classified (any cycle)
        Assert.Equal(DeviceFunctionEffect.Memory, ClassifyLocalFunction(name));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Classify_ChainedConstructor_IncludesTheConstructorItCalls() =>
        Assert.Equal(DeviceFunctionEffect.Memory,
            DeviceFunctionEffects.Classify(
                GetType("EffectCases.Chained").InstanceConstructors.First(static c => c.Parameters.Length == 1),
                s_compilation));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("System.Math", "Max", nameof(DeviceFunctionEffect.None))]
    [InlineData("System.MathF", "Sqrt", nameof(DeviceFunctionEffect.None))]
    [InlineData("System.Numerics.BitOperations", "PopCount", nameof(DeviceFunctionEffect.None))]
    [InlineData("Kassyi.Curius.Core.Gpu", "AtomicAdd", nameof(DeviceFunctionEffect.Memory))]
    [InlineData("Kassyi.Curius.Core.Gpu", "SyncThreads", nameof(DeviceFunctionEffect.Memory))]
    [InlineData("Kassyi.Curius.Core.Gpu", "AddWithCarry", nameof(DeviceFunctionEffect.RefParameters))]
    public void Classify_IntrinsicWithoutBody_ByDeclaration(string type, string name, string expected) =>
        Assert.Equal(Enum.Parse<DeviceFunctionEffect>(expected), Classify(type, name));

    private static DeviceFunctionEffect Classify(string type, string name) =>
        DeviceFunctionEffects.Classify(GetType(type).GetMembers(name).OfType<IMethodSymbol>().First(), s_compilation);

    private static DeviceFunctionEffect ClassifyConstructor(string type) =>
        DeviceFunctionEffects.Classify(
            GetType(type).InstanceConstructors.First(static c => c.Parameters.Length > 0), s_compilation);

    private static DeviceFunctionEffect ClassifyLocalFunction(string name)
    {
        var function = s_compilation.SyntaxTrees
            .SelectMany(static tree => tree.GetRoot().DescendantNodes().OfType<LocalFunctionStatementSyntax>())
            .First(f => f.Identifier.ValueText == name);
        var model = s_compilation.GetSemanticModel(function.SyntaxTree);
        var symbol = model.GetDeclaredSymbol(function) as IMethodSymbol ??
                     throw new InvalidOperationException($"Local function '{name}' not found.");
        return DeviceFunctionEffects.Classify(symbol, s_compilation);
    }

    private static INamedTypeSymbol GetType(string metadataName) =>
        s_compilation.GetTypeByMetadataName(metadataName) ??
        throw new InvalidOperationException($"Type '{metadataName}' not found.");
}
