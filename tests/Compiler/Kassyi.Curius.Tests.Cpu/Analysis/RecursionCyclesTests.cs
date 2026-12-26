#nullable enable
using System.Text;
using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Tests.Shared.Analysis;

/// <summary>
/// The functions that can reach themselves are the ones that check the stack: a cycle of any length, a struct member,
/// a method of a constructed generic and a local function, and no function that only calls into a cycle or shares a
/// callee.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class RecursionCyclesTests
{
    private const string TestCase = "Analysis/RecursionCycleCases.cs";

    private static readonly CSharpCompilation s_compilation =
        RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("SelfLoop")]
    [InlineData("PingA")]
    [InlineData("PingB")]
    [InlineData("RingA")]
    [InlineData("RingB")]
    [InlineData("RingC")]
    [InlineData("Count")]
    public void IsRecursive_FunctionInCycle_ReturnsTrue(string name) =>
        Assert.True(RecursionCycles.IsRecursive(Method(name), s_compilation));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("EntersCycle")]
    [InlineData("Top")]
    [InlineData("Left")]
    [InlineData("Right")]
    [InlineData("Leaf")]
    [InlineData("Plain")]
    [InlineData("ThroughStructMember")]
    [InlineData("FunctionWithPlainLocal")]
    public void IsRecursive_FunctionOutsideEveryCycle_ReturnsFalse(string name) =>
        Assert.False(RecursionCycles.IsRecursive(Method(name), s_compilation));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsRecursive_ConstructedGeneric_FollowsTheTypeArgument()
    {
        // Run<Down> -> Down.Next -> Run<Down>; Run<Stop> -> Stop.Next ends
        Assert.True(RecursionCycles.IsRecursive(Constructed("Run", "Down"), s_compilation));
        Assert.False(RecursionCycles.IsRecursive(Constructed("Run", "Stop"), s_compilation));
    }

    // Grow<int> -> Grow<Box<int>> -> ...: the walk ends at the repeated definition instead of building larger types
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsRecursive_NewConstructionAtEveryTurn_EndsAndFollowsTheDefinition()
    {
        Assert.True(RecursionCycles.IsRecursive(
                Method("Grow").Construct(s_compilation.GetSpecialType(SpecialType.System_Int32)), s_compilation));
        Assert.False(RecursionCycles.IsRecursive(Method("GrowEntry"), s_compilation));
        Assert.NotNull(RecursionCycles.Describe(Method("GrowKernel"), s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void HasRecursiveLocalFunction_LocalFunctionCallingItself_ReturnsTrue()
    {
        Assert.True(HasRecursiveLocal("FunctionWithLocalCycle"));
        Assert.False(HasRecursiveLocal("FunctionWithPlainLocal"));
        Assert.False(HasRecursiveLocal("Leaf"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Describe_KernelReachingCycle_NamesTheFunction()
    {
        Assert.Contains("RingB", RecursionCycles.Describe(Method("CycleKernel"), s_compilation));
        Assert.Contains("Run", RecursionCycles.Describe(Method("StaticAbstractCycleKernel"), s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Describe_KernelWithoutCycle_ReturnsNull()
    {
        Assert.Null(RecursionCycles.Describe(Method("DiamondKernel"), s_compilation));
        Assert.Null(RecursionCycles.Describe(Method("StaticAbstractStopKernel"), s_compilation));
    }

    // More recursive functions than the message shows: the first four are named, the rest are only counted
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Describe_MoreRecursiveFunctionsThanShown_NamesFourAndCountsTheRest()
    {
        const int Count = 6;
        var source = new StringBuilder();
        source.AppendLine("using Kassyi.Curius.Core;").AppendLine("namespace P;").AppendLine("public static class C {");
        for (var i = 0; i < Count; i++)
        {
            source.AppendLine($"[GpuDeviceFunction] public static int F{i}(int x) => x == 0 ? 0 : F{i}(x - 1);");
        }

        var calls = string.Join(" + ", Enumerable.Range(0, Count).Select(static i => $"F{i}(a[0])"));
        source.Append($"[GpuKernel] public static void K(int[] a) {{ a[0] = {calls}; }} }}");
        var compilation = RoslynTestUtility.CreateCompilation(source.ToString());
        var kernel = compilation.GetSymbolsWithName("K", SymbolFilter.Member).OfType<IMethodSymbol>().Single();

        var description = Assert.IsType<string>(RecursionCycles.Describe(kernel, compilation));

        var parts = description.Split("; ");
        Assert.Equal(5, parts.Length);
        for (var i = 0; i < 4; i++)
        {
            Assert.StartsWith($"F{i} at ", parts[i], StringComparison.Ordinal);
        }

        Assert.Equal("and 2 more", parts[4]);
    }

    // A cycle and a chain of thousands of functions: the search is iterative (a recursive one would use up the stack) and
    // the components are found once, not once per function
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(3000, true)]
    [InlineData(3000, false)]
    public void IsRecursive_LongRingOrChain_FollowsTheComponent(int length, bool ring)
    {
        var source = new StringBuilder();
        source.AppendLine("using Kassyi.Curius.Core;").AppendLine("namespace P;").AppendLine("public static class C {");
        for (var i = 0; i < length; i++)
        {
            var next = ring ? $"F{(i + 1) % length}(x - 1)" : i + 1 < length ? $"F{i + 1}(x)" : "x";
            source.AppendLine($"[GpuDeviceFunction] public static int F{i}(int x) => x == 0 ? 0 : {next};");
        }

        source.Append("[GpuKernel] public static void K(int[] a) { a[0] = F0(a[0]); } }");
        var compilation = RoslynTestUtility.CreateCompilation(source.ToString());
        IMethodSymbol Function(string name) =>
            compilation.GetSymbolsWithName(name, SymbolFilter.Member).OfType<IMethodSymbol>().Single();

        Assert.Equal(ring, RecursionCycles.IsRecursive(Function("F0"), compilation));
        Assert.Equal(ring, RecursionCycles.IsRecursive(Function($"F{length - 1}"), compilation));
        Assert.Equal(ring, RecursionCycles.Describe(Function("K"), compilation) != null);
    }

    // What the check asks for beyond its margin: the deepest chain below the function and the next frame of its cycle.
    // A frame that holds a stackalloc holds the 16 bytes of its span too
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("F", 0, 0)] // small frames stay with the margin
    [InlineData("OverLeaf", 40_016, 40_016)] // the leaf it calls
    [InlineData("OverChain", 80_032, 80_032)] // two frames in a row, not two calls side by side
    [InlineData("OverSiblings", 40_016, 40_016)]
    [InlineData("Own", 40_016, 80_016)] // the next level; on the managed path its own stackalloc too
    [InlineData("OwnArray", 40_000, 0)] // new T[N] is on the heap of the managed path
    [InlineData("OverStruct", 40_000, 40_000)] // a struct local
    [InlineData("OverGeneric", 40_000, 40_000)] // a local of the type argument
    [InlineData("OverRecursive", 40_016, 40_016)] // up to the check of the other recursion
    public void GetReserve_FramesUntilTheNextCheck_AddsTheDeepestChain(string name, long native, long managed)
    {
        const string Source = """
            using System; using Kassyi.Curius.Core;
            namespace P;
            [System.Runtime.CompilerServices.InlineArray(10_000)] public struct Big { public int E; }
            public static class C
            {
                [GpuDeviceFunction]
                static int Leaf(int n) { Span<int> b = stackalloc int[10_000]; return b[n]; }
                [GpuDeviceFunction]
                static int Middle(int n) { Span<int> b = stackalloc int[10_000]; return b[n] + Leaf(n); }
                [GpuDeviceFunction]
                static int InStruct(int n) { Big b = default; return b[n]; }
                [GpuDeviceFunction]
                static int InGeneric<T>(T v) where T : unmanaged { T b; b = v; return 0; }
                [GpuDeviceFunction]
                static int F(int n) => n == 0 ? 0 : F(n - 1);
                [GpuDeviceFunction]
                static int OverLeaf(int n) => n == 0 ? 0 : Leaf(n) + OverLeaf(n - 1);
                [GpuDeviceFunction]
                static int OverChain(int n) => n == 0 ? 0 : Middle(n) + OverChain(n - 1);
                [GpuDeviceFunction]
                static int OverSiblings(int n) =>
                    n == 0 ? 0 : Leaf(n) + Leaf(n) + OverSiblings(n - 1);
                [GpuDeviceFunction]
                static int Own(int n) { Span<int> b = stackalloc int[10_000];
                    return n == 0 ? 0 : b[n] + Own(n - 1); }
                [GpuDeviceFunction]
                static int OwnArray(int n) { int[] b = new int[10_000]; return n == 0 ? 0 : b[n] + OwnArray(n - 1); }
                [GpuDeviceFunction]
                static int OverStruct(int n) => n == 0 ? 0 : InStruct(n) + OverStruct(n - 1);
                [GpuDeviceFunction]
                static int OverGeneric(int n) => n == 0 ? 0 : InGeneric<Big>(default) + OverGeneric(n - 1);
                [GpuDeviceFunction]
                static int OverRecursive(int n) => n == 0 ? 0 : Own(n) + OverRecursive(n - 1);
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var method = compilation.GetSymbolsWithName(name, SymbolFilter.Member).OfType<IMethodSymbol>().Single();

        var reserve = RecursionCycles.GetReserve(method, compilation);

        Assert.Equal((native, managed), (reserve.Native, reserve.Managed));
    }

    // The bodies of another assembly are not there to measure: the library records what a call of its function uses, and
    // in the record of a struct what a member without a record of its own (a constructor) uses
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("OverSmall", 0)]
    [InlineData("OverFunction", 40_016)]
    [InlineData("OverMember", 40_016)]
    [InlineData("OverConstructor", 40_016)]
    public void GetReserve_FunctionOfAnotherAssembly_AddsTheBytesOfItsRecord(string name, long bytes)
    {
        var library = DeviceLibraryBuilder.Build("RecursionLibrary", null, """
            using System; using Kassyi.Curius.Core;
            namespace L;
            public partial struct Reader
            {
                public int Seed;
                public Reader(int n) { Span<int> b = stackalloc int[10_000]; Seed = b[n]; }
                [GpuDeviceFunction]
                public int Read(int n) { Span<int> b = stackalloc int[10_000]; return b[n] + Seed; }
            }
            public static partial class Lib
            {
                [GpuDeviceFunction]
                public static int Small(int n) => n + 1;
                [GpuDeviceFunction]
                public static int Large(int n) { Span<int> b = stackalloc int[10_000]; return b[n]; }
                [GpuDeviceFunction]
                public static int Use(Reader reader, int n) => reader.Read(n);
            }
            """);
        var compilation = DeviceLibraryBuilder.CreateConsumer("""
            using Kassyi.Curius.Core;
            namespace P;
            public static partial class C
            {
                [GpuDeviceFunction]
                static int OverSmall(int n) => n == 0 ? 0 : L.Lib.Small(n) + OverSmall(n - 1);
                [GpuDeviceFunction]
                static int OverFunction(int n) => n == 0 ? 0 : L.Lib.Large(n) + OverFunction(n - 1);
                [GpuDeviceFunction]
                static int OverMember(ref L.Reader reader, int n) =>
                    n == 0 ? 0 : reader.Read(n) + OverMember(ref reader, n - 1);
                [GpuDeviceFunction]
                static int OverConstructor(int n) => n == 0 ? 0 : new L.Reader(n).Seed + OverConstructor(n - 1);
            }
            """, library);
        var method = compilation.GetSymbolsWithName(name, SymbolFilter.Member).OfType<IMethodSymbol>().Single();

        var reserve = RecursionCycles.GetReserve(method, compilation);

        Assert.Equal((bytes, bytes), (reserve.Native, reserve.Managed));
    }

    private static IMethodSymbol Method(string name) =>
        s_compilation.GetSymbolsWithName(name, SymbolFilter.Member).OfType<IMethodSymbol>().Single();

    private static IMethodSymbol Constructed(string name, string typeArgument)
    {
        var definition = Method(name);
        var argument = s_compilation.GetSymbolsWithName(typeArgument, SymbolFilter.Type).OfType<ITypeSymbol>().Single();
        return definition.Construct(argument);
    }

    private static bool HasRecursiveLocal(string name)
    {
        var syntax = Method(name).DeclaringSyntaxReferences.Single().GetSyntax();
        var model = s_compilation.GetSemanticModel(syntax.SyntaxTree);
        return RecursionCycles.HasRecursiveLocalFunction(syntax, model);
    }
}
