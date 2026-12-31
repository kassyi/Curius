using System.Globalization;
using Kassyi.Curius.Compiler.Aot;
using Kassyi.Curius.Compiler.Marshaling;
using Kassyi.Curius.Compiler.Transpiler;
using Microsoft.CodeAnalysis.Text;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// Verifies CURI0138: a struct member that needs a managed copy (it expands an operator macro) and that a kernel runs
/// although Curius cannot copy it (#1073). A member that has a copy, or that needs none, is not reported, and only the
/// dialect with a managed path warns.
/// </summary>
[Category(TestCategory.Compiler)]
public class ManagedMemberCopyDiagnosticsTests
{
    private static readonly string s_id = CuriusDiagnostics.MemberWithoutManagedCopy.Id;

    private static readonly string s_source =
        RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_Uncopied.cu.cs");

    private static readonly string s_hiddenSource =
        RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_HiddenCalls.cu.cs");

    private static readonly string s_formsSource =
        RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_HiddenForms.cu.cs");

    private static readonly string s_hostSource =
        RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_HostMembers.cu.cs");

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Member_WithoutCopy_WarnsAtItsUse()
    {
        var diagnostics = await KernelDiagnostics.RunAsync(s_source, "Cpu");

        Assert.Equal(
            [
                (DiagnosticOrigin.Analyzer, 108, 16, 108, 52),
                (DiagnosticOrigin.Analyzer, 109, 9, 109, 63),
                (DiagnosticOrigin.Analyzer, 110, 17, 110, 39),
                (DiagnosticOrigin.Analyzer, 111, 17, 111, 34),
                (DiagnosticOrigin.Analyzer, 113, 18, 113, 26),
                (DiagnosticOrigin.Analyzer, 114, 16, 114, 42),
                (DiagnosticOrigin.Analyzer, 115, 16, 115, 45),
                (DiagnosticOrigin.Analyzer, 117, 9, 117, 20),
                (DiagnosticOrigin.Analyzer, 149, 16, 149, 44),
                (DiagnosticOrigin.Analyzer, 170, 16, 170, 45),
                (DiagnosticOrigin.Analyzer, 193, 16, 193, 46),
                (DiagnosticOrigin.Analyzer, 220, 18, 220, 31)
            ],
            diagnostics.Ranges(s_id));
        Assert.DoesNotContain(diagnostics, static d => d.Id == "CURI0048");
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(108, "'MemberCopyRepro.NotPartial.Dispose()'", "Declare 'MemberCopyRepro.NotPartial' as partial.")]
    [InlineData(109, "'MemberCopyRepro.NotPartialOuter.Inner.Dispose()'", "Declare 'MemberCopyRepro.NotPartialOuter' as partial.")]
    [InlineData(110, "a constructor", "Move the code into a [GpuDeviceFunction] method")]
    [InlineData(111, "a conversion operator", "Move the code into a [GpuDeviceFunction] method")]
    [InlineData(113, "a property with a backing field", "'MemberCopyRepro.WithProperties.Backed'")]
    [InlineData(114, "'MemberCopyRepro.WithConstructor", "a constructor")]
    [InlineData(115, "'MemberCopyRepro.Hidden'", "Declare that type without 'file'.")]
    [InlineData(117, "'MemberCopyRepro.Key.CompareTo", "Declare 'MemberCopyRepro.Key' as partial.")]
    [InlineData(149, "its copy cannot expand an operator macro", "assign 'sum' first")]
    [InlineData(170, "its copy cannot expand an operator macro", "'+'")]
    [InlineData(193, "Curius cannot copy a member of this form", "async")]
    [InlineData(220, "a property that is not an instance property of a struct", "[GpuDeviceFunction]")]
    public async Task Member_WithoutCopy_MessageNamesReasonAndAdvice(int line, string first, string second)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(s_source, "Cpu");

        var diagnostic = Assert.Single(diagnostics, d => d.Id == s_id && d.StartLine == line);
        Assert.Contains(first, diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains(second, diagnostic.Message, StringComparison.Ordinal);
    }

    // C# runs these members without naming them. Lines 57 to 63 hold ??, a tuple conversion, ++, the element conversion
    // of a foreach, a deconstruction and a conversion to an interface; the second kernel holds the same forms on values
    // without a macro
    // mutant: ManagedMemberCopies.cs:FindUses the loop over HiddenMemberCalls.Of removed
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(57, "'MemberCopyHidden.Wide")]
    [InlineData(59, "'MemberCopyHidden.Wide")]
    [InlineData(60, "'MemberCopyHidden.Wide")]
    [InlineData(61, "'MemberCopyHidden.Wide")]
    [InlineData(62, "'MemberCopyHidden.Wide.Deconstruct")]
    [InlineData(63, "'MemberCopyHidden.Item.Price'")]
    public async Task HiddenCall_OfMemberWithoutCopy_Warns(int line, string member)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(s_hiddenSource, "Cpu");

        Assert.Contains(diagnostics, d => d.Id == s_id && d.StartLine == line &&
                                          d.Message.Contains(member, StringComparison.Ordinal));
        Assert.DoesNotContain(diagnostics, static d => d.Id == s_id && d.StartLine is < 57 or > 63);
    }

    // P: every form in which C# runs a member without a name reports that member, and no other one. The conversions of a
    // struct that is boxed through a correct interface, and the members of a type argument whose type parameter allows
    // neither an interface member nor new T(), are not run; nor does a T? or a SharedMemory<T> create its T. A required
    // property and a member with async code have no copy, and a float Sum needs none
    // mutant: HiddenMemberCalls.cs:AddCalls the case of the form removed
    // mutant: HiddenMemberCalls.cs:OfTypeArguments without AddConstructors, or AddConstructors for every assembly
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("coalesce", "Wide.op_Implicit(Wide)")]
    [InlineData("positional pattern", "Wide.Deconstruct(out int, out int)")]
    [InlineData("length of a list pattern", "CountedList.Length")]
    [InlineData("element of a list pattern", "IndexedList.this[]")]
    [InlineData("slice pattern", "SlicedList.Slice(int, int)")]
    [InlineData("length of an index", "CountedList.Length")]
    [InlineData("element of an index", "IndexedList.this[]")]
    [InlineData("length of a range", "CountedList.Length")]
    [InlineData("slice of a range", "SlicedList.Slice(int, int)")]
    [InlineData("constraint of a method", "Item.Price")]
    [InlineData("constraint that inherits", "Item.Price")]
    [InlineData("constraint of a type", "Item.Price")]
    [InlineData("constraint of a constructor", "Item.Price")]
    [InlineData("constraint of a property", "Item.Price")]
    [InlineData("constraint of an indexer", "Item.Price")]
    [InlineData("constraint of a conversion", "Item.Price")]
    [InlineData("constraint of an outer type", "Item.Price")]
    [InlineData("constraint that is a type parameter", "Item.Price")]
    [InlineData("constraint of a local function", "Item.Price")]
    [InlineData("new under a constructor constraint", "Fresh constructor")]
    [InlineData("new under an unmanaged constraint", "Fresh constructor")]
    [InlineData("new in a property", "Fresh constructor")]
    [InlineData("new behind another generic type", "Fresh constructor")]
    [InlineData("new in a local function", "Fresh constructor")]
    [InlineData("tuple element of foreach", "Wide.op_Implicit(int)")]
    [InlineData("deconstruction in foreach", "Wide.Deconstruct(out int, out int)")]
    [InlineData("conversion in a deconstruction", "Wide.op_Implicit(int)")]
    [InlineData("conversion after a Deconstruct", "Wide.op_Implicit(int)")]
    [InlineData("nested deconstruction", "Wide.Deconstruct(out int, out int)")]
    [InlineData("checked conversion", "Narrow.op_CheckedExplicit(Narrow)")]
    [InlineData("boxed override", "Named.GetHashCode()")]
    [InlineData("truth of a tuple comparison", "Truth.op_True(Truth)")]
    [InlineData("required property", "Demanded.Price")]
    [InlineData("async local function", "Later.Dispose()")]
    public async Task HiddenCall_OfForm_NamesTheMemberItRuns(string form, string member)
    {
        var lines = SourceText.From(s_formsSource).Lines;
        var line = lines.First(text =>
            text.ToString().AsSpan().TrimEnd().EndsWith("// form: " + form, StringComparison.Ordinal));
        var diagnostics = await KernelDiagnostics.RunAsync(s_formsSource, "Cpu");

        var diagnostic = Assert.Single(diagnostics, d => d.Id == s_id && d.StartLine == line.LineNumber + 1);
        Assert.Contains($"'MemberCopyForms.{member}'", diagnostic.Message, StringComparison.Ordinal);
        Assert.All(diagnostics.Where(static d => d.Id == s_id),
            d => Assert.Contains("// form: ", lines[d.StartLine - 1].ToString(), StringComparison.Ordinal));
    }

    // An assembly is the user's when it references Core, whatever its name is
    // mutant: ImportedStructMembers.cs:IsFrameworkOrCore without ReferencesCore
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Microsoft.Sample")]
    [InlineData("System.Sample")]
    public async Task HiddenCall_InAssemblyWithFrameworkName_IsReported(string assemblyName)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_formsSource).WithAssemblyName(assemblyName);
        var expected = await KernelDiagnostics.RunAsync(s_formsSource, "Cpu");

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");

        Assert.Equal(expected.Count(static d => d.Id == s_id), run.Analyzer.Count(static d => d.Id == s_id));
        Assert.Contains(run.Analyzer, static d => d.Id == s_id &&
            d.GetMessage(CultureInfo.InvariantCulture).Contains("Fresh constructor", StringComparison.Ordinal));
    }

    // .NET cannot load a type whose interface names larger and larger constructions of it: only the managed path stops
    // Types that grow once, swap their type arguments or are only nested deeply are not reported.
    // mutant: StructTypeExpansion.cs:NamesEndlessThroughInterfaces `return false` does not end; run it with a memory limit
    // mutant: StructTypeExpansion.cs:AddEdges makes each edge expansive (Swaps)
    // mutant: StructTypeExpansion.cs:Find without the cycle, each expansive edge counts (GrowsOnce)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task HiddenCall_OfTypeArgumentsWithoutEnd_WarnsAndCompiles()
    {
        var source = RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_EndlessTypeArguments.cu.txt");
        var diagnostics = await KernelDiagnostics.RunAsync(source, "Cpu");
        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, "Cpu");

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, static diagnostic =>
        {
            Assert.Equal(s_id, diagnostic.Id);
            Assert.Contains("grow without end", diagnostic.Message, StringComparison.Ordinal);
        });
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
    }

    // A few definitions can name more constructions, or longer names, than a build can look at. The managed path runs
    // such a kernel, unless one of the definitions holds a member without a copy
    // mutant: TypeArgumentMembers.cs:AddTo without the DefinitionWalks (no diagnostic)
    // mutant: TypeArgumentMembers.cs:TryAddOfGeneric without the limit does not end; run it with a memory limit
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task HiddenCall_OfTypeArgumentsWithManyConstructions_IsFoundFromTheDefinitions()
    {
        var source = RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_ManyTypeArguments.cu.txt");
        var diagnostics = await KernelDiagnostics.RunAsync(source, "Cpu");
        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, "Cpu");

        var lines = SourceText.From(source).Lines;
        Assert.Equal(["LongNamesToMacro", "LongArrayNamesToMacro", "ManyOrdersToMacro"], diagnostics.Select(diagnostic =>
        {
            Assert.Equal(s_id, diagnostic.Id);
            Assert.Contains("'MemberCopyMany.Loud<T>.K'", diagnostic.Message, StringComparison.Ordinal);
            // The kernel is the last one declared at or above the line of the diagnostic
            const string Declaration = "public static void ";
            var kernel = lines.Take(diagnostic.StartLine)
                .Select(static line => line.ToString())
                .Last(static line => line.Contains(Declaration, StringComparison.Ordinal));
            var name = kernel.AsSpan(kernel.IndexOf(Declaration, StringComparison.Ordinal) + Declaration.Length);
            return name[..name.IndexOf('(')].ToString();
        }));
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
    }

    // The library records a generic struct by its constructions, and a walk over definitions asks about the definition
    // mutant: ManagedMemberCopies.cs:RunsWrongOutside without the records of the constructions
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task HiddenCall_OfLibraryStructBehindManyConstructions_IsReported()
    {
        const string library = """
            using Kassyi.Curius.Core;
            namespace MemberCopyLibrary;
            public partial struct Sum
            {
                public int V;
                [GpuOperatorMacro(typeof(Sum), nameof(Add))]
                public static Sum operator +(Sum left, Sum right) => throw new GpuOnlyException();
                [GpuDeviceFunction]
                public static void Add(ref Sum result, Sum left, Sum right) => result.V = left.V + right.V;
            }
            public partial struct Counter<T> where T : struct
            {
                public int V;
                public int K { get { Sum c = default; c = new Sum { V = V } + new Sum { V = V }; return c.V; } }
            }
            public static partial class Exports
            {
                [GpuDeviceFunction]
                public static int Read(Counter<int> counter) => counter.V;
            }
            """;
        const string consumer = """
            using Kassyi.Curius.Core;
            namespace MemberCopyMany;
            public partial struct Counted<T> : IMark where T : struct
            {
                public MemberCopyLibrary.Counter<T> Inner;
                public int K => Inner.K;
            }
            public static partial class LibraryKernels
            {
                [GpuKernel, SkipSnapshotConsistency("Sad Path")]
                public static void Library(int[] result) => result[0] = default(Holder<Level0<int, Counted<int>>>).Next;
            }
            """;
        var (_, exported, _) = GeneratorTestRunner.RunGenerator(
            RoslynTestUtility.CreateCompilation(library).WithAssemblyName("MemberCopyLibrary"), "Cpu");
        Assert.DoesNotContain(exported.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var compilation = RoslynTestUtility.CreateCompilation(
                consumer,
                RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_ManyTypeArguments.cu.txt"))
            .AddReferences(exported.ToMetadataReference());

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu");

        Assert.Contains(run.Analyzer, static d => d.Id == s_id &&
            d.GetMessage(CultureInfo.InvariantCulture).Contains("Counted<T>.K", StringComparison.Ordinal));
    }

    // The GPU and the native path run these kernels correctly, so a launch that only the managed path stops is a warning
    // for every CPU model. Two of them live across a barrier in a way that only stacks keep
    // mutant: CpuModelChoice.cs:FindLauncherObstacle without Stopped (CURI0039 and CURI0137)
    // mutant: KernelModelReports.cs:NeedsStackForm without Stopped (CURI0137)
    // mutant: ManagedStackForms.cs:CollectKernel without Stopped (an unused stack form)
    // mutant: HeldRefLocalReports.cs:CreateKernelStackStatuses without Stopped (CURI0039 under the project switch)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("")]
    [InlineData("Stack")]
    public async Task Member_WithoutCopyInKernelOnStacks_OnlyWarns(string managedModel)
    {
        var options = new Dictionary<string, string>
        {
            ["build_property.CuriusNativeStacksAvailable"] = "true",
            ["build_property.CuriusManagedBarrierModel"] = managedModel
        };
        var source = RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_OnStacks.cu.cs");
        var compilation = RoslynTestUtility.CreateCompilation(source);

        var run = await KernelDiagnostics.RunCompilationAsync(compilation, "Cpu", options);
        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, "Cpu", options);

        Assert.Equal([s_id, s_id, s_id, s_id, s_id],
            run.Analyzer.Concat(run.Generator)
                .Where(static d => d.Severity >= DiagnosticSeverity.Warning)
                .Select(static d => d.Id));
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        // No stack form is written for a kernel whose managed launch throws
        Assert.DoesNotContain(output.SyntaxTrees, static tree =>
            tree.ToString().Contains("__curius_stackmodel_MemberCopyOnStacks__Kernels__HeldSpan", StringComparison.Ordinal) ||
            tree.ToString().Contains("__curius_stackmodel_MemberCopyOnStacks__Kernels__AsksForStacks",
                StringComparison.Ordinal));
    }

    // A body that calls a method without [GpuDeviceFunction] by its name never runs on the GPU (CURI0107), so what
    // that method runs stops no launch. A default interface member is not called like that
    // mutant: ManagedMemberCopies.cs:IsHostCall `=> false` (HostNamed)
    // mutant: ManagedMemberCopies.cs:FindsRewrite skips every use (DeviceNamed)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task HiddenCall_OfMemberForTheHost_IsNotReported()
    {
        var diagnostics = await KernelDiagnostics.RunAsync(s_hostSource, "Cpu");

        var messages = diagnostics.Where(static d => d.Id == s_id).Select(static d => d.Message).ToArray();
        Assert.Equal(2, messages.Length);
        Assert.Contains(messages, static m => m.Contains("'MemberCopyHost.DeviceNamed.Name", StringComparison.Ordinal));
        Assert.Contains(messages, static m => m.Contains("IDefaultPrice.DefaultPrice()", StringComparison.Ordinal));
    }

    // A call by the name of an interface member names no host method: device code can run it through a constraint
    // mutant: ManagedMemberCopies.cs:IsHostCall without the check of an interface (ReadDefault)
    // mutant: ManagedMemberCopies.cs:IsHostCall without the comparison of the definitions (ShowPrice)
    // mutant: ManagedMemberCopies.cs:FindsRewrite skips an Endless use (Endless)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("HostMembers.cu.cs", "MemberCopyHost.Constrained", "ReadDefault")]
    [InlineData("HostMembers.cu.cs", "MemberCopyHost.Constrained", "ShowPrice")]
    [InlineData("EndlessTypeArguments.cu.txt", "MemberCopyEndless.Kernels", "Endless")]
    [InlineData("EndlessTypeArguments.cu.txt", "MemberCopyEndless.Kernels", "EndlessBranches")]
    public void RunsWrong_OfMemberNotNamedByTheBody_IsTrue(string testCase, string typeName, string methodName)
    {
        var source = RoslynTestUtility.ReadTestCase($"Analyzers/ManagedMemberCopy_{testCase}");
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var type = compilation.GetTypeByMetadataName(typeName);
        Assert.NotNull(type);

        var method = type.GetMembers(methodName).OfType<IMethodSymbol>().Single();

        Assert.True(ManagedMemberCopies.RunsWrong(method, compilation));
    }

    // A getter or a conversion runs in the type-key scope of its own closed struct, so a using, a conversion or a truth test of that
    // struct is right as written; CURI0128 reports those of another one
    // mutant: ManagedRewriteClassifier.cs:IsTypeKeyedUse without the using (OwnType)
    // mutant: ManagedRewriteClassifier.cs:IsTypeKeyedUse without HasOperatorScope (op_Explicit)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("TypeKeyedDisposeKernels", "DisposeScopeCell`1", "get_OwnType")]
    [InlineData("TypeKeyedOperatorInScopeKernels", "OperatorInScopeCell`1", "op_Explicit")]
    public void RunsWrong_OfMemberInItsOwnTypeKeyScope_IsFalse(string testCase, string typeName, string methodName)
    {
        var source = RoslynTestUtility.ReadTestCase($"Analyzers/SharedMemoryTypeKeyScope/{testCase}.cu.cs");
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var type = compilation.GetTypeByMetadataName(
            $"Kassyi.Curius.Tests.Shared.TestCases.Analyzers.SharedMemoryTypeKeyScope.{typeName}");
        Assert.NotNull(type);

        // The last op_Explicit is the one that converts the struct to int first
        var method = type.GetMembers(methodName).OfType<IMethodSymbol>().Last();

        Assert.False(ManagedMemberCopies.RunsWrong(method, compilation));
    }

    // The record of an exported struct lists what the device code of another assembly could run
    // mutant: ManagedMemberCopies.cs:ListMembersWithoutCopy without the check of a private method (Hidden)
    // mutant: ManagedMemberCopies.cs:ListMembersWithoutCopy leaves out every private member (IReadable.Read)
    // mutant: ManagedMemberCopies.cs:IsHostCall `=> false` (Format)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ExportedList_OfStructWithHostMembers_HoldsTheMembersAConsumerRuns()
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_hostSource);
        var type = compilation.GetTypeByMetadataName("MemberCopyHost.Exported");
        Assert.NotNull(type);

        var members = ManagedMemberCopies.ListMembersWithoutCopy(type, compilation);

        Assert.Equal(
            [
                "M:MemberCopyHost.Exported.#ctor(System.Int32)",
                "M:MemberCopyHost.Exported.Deconstruct(System.Int32@,System.Int32@)",
                "M:MemberCopyHost.Exported.GetHashCode",
                "M:MemberCopyHost.Exported.MemberCopyHost#IReadable#Read",
                "M:MemberCopyHost.Exported.get_Price"
            ],
            members.AsImmutableArray().Order(StringComparer.Ordinal));
    }

    // A consumer cannot use a struct whose text failed in both dialects, so only its record says so
    // mutant: DeviceExportEmitter.cs:CreateStructRecord `cuda.Failed || cpp.Failed`
    // mutant: DeviceExportEmitter.cs:CreateStructRecord without the check of a failed text
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    public void ExportedList_OfStructWithFailedText_NeedsOneUsableDialect(bool cudaFails, bool cppFails,
        bool isListed)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_hostSource);
        var type = compilation.GetTypeByMetadataName("MemberCopyHost.Exported");
        Assert.NotNull(type);

        var record = DeviceExportEmitter.CreateStructRecord(type, compilation,
            new StructDialectText("", "", cudaFails, default, default, ""),
            new StructDialectText("", "", cppFails, default, default, ""));

        Assert.Equal(isListed, !record.Traits.MembersWithoutManagedCopy.IsDefaultOrEmpty);
    }

    // Around a yield, the copy opens a try, which would hide the local function from the code before it
    // mutant: ManagedMemberCopies.cs:CanOpenUsing `=> true`
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Using_AroundYieldAndLocalFunction_WarnsAndCompiles()
    {
        var source = RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_YieldLocalFunction.cu.cs");
        var diagnostics = await KernelDiagnostics.RunAsync(source, "Cpu");
        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, "Cpu");

        var diagnostic = Assert.Single(diagnostics, static d => d.Id == s_id);
        Assert.Contains("Declare the local function before the 'using'.", diagnostic.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
    }

    // The CUDA dialect copies no C#
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Member_WithoutCopyOnCuda_IsNotReported()
    {
        var diagnostics = await KernelDiagnostics.RunAsync(s_source, "Cuda");

        Assert.DoesNotContain(diagnostics, static d => d.Id == s_id);
    }

    // The warning does not stop the build: only the managed launch throws, and the generated code compiles
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Member_WithoutCopy_GeneratedCodeCompiles()
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_source, "Cpu");

        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
    }
}
