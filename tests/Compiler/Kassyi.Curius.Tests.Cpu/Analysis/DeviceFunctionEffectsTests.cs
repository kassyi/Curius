#nullable enable
using System.Text;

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

    // The effect of the last function reaches the first one through every depth: around the limit of nested walks of
    // CallPath (32), and far past the depth where nested walks run out of stack (about 230)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(65)]
    [InlineData(250)]
    [InlineData(1000)]
    public void Classify_LongCallChain_HasTheEffectOfTheLastFunction(int depth)
    {
        // mutant: CallPath.Walk caching its effect while a callee is put off (every chain past the limit is Memory)
        Assert.Equal(DeviceFunctionEffect.None, ClassifyChain(depth, "int v = a; v = 1; return v;"));
        Assert.Equal(DeviceFunctionEffect.RefParameters, ClassifyChain(depth, "a = 1; return a;"));
        Assert.Equal(DeviceFunctionEffect.Memory, ClassifyChain(depth, "data[0] = 1; return a;"));
    }

    // A cycle longer than the limit of nested walks is found as well: the path goes along with the callee that is put
    // off
    // mutant: CallPath.Classify returning None for an open function (every depth fails), or giving the callee that is
    // put off an empty path (the classification never ends)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(250)]
    public void Classify_LongCallCycle_IsMemory(int depth) =>
        Assert.Equal(DeviceFunctionEffect.Memory,
            ClassifyChain(depth, $"return a == 0 ? 0 : F{depth}(ref a, data);"));

    private static DeviceFunctionEffect ClassifyChain(int depth, string lastBody)
    {
        var source = new StringBuilder("using Kassyi.Curius.Core;\npublic static class Chain\n{\n");
        source.Append($"[GpuDeviceFunction] static int F0(ref int a, int[] data) {{ {lastBody} }}\n");
        for (var i = 1; i <= depth; i++)
        {
            // Each function asks twice: without the cache the walk would take 2^depth steps
            source.Append(
                $"[GpuDeviceFunction] static int F{i}(ref int a, int[] data) => " +
                $"F{i - 1}(ref a, data) + F{i - 1}(ref a, data);\n");
        }

        var compilation = RoslynTestUtility.CreateCompilation(source.Append('}').ToString());
        var chain = compilation.GetTypeByMetadataName("Chain") ??
                    throw new InvalidOperationException("Type 'Chain' not found.");
        return DeviceFunctionEffects.Classify(chain.GetMembers($"F{depth}").OfType<IMethodSymbol>().Single(), compilation);
    }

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
