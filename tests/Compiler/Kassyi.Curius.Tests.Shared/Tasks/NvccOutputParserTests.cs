using Xunit;
using Kassyi.Curius.Compiler.Tasks;
using Kassyi.Curius.Tests.Shared.Tasks;

namespace Kassyi.Curius.Tests.Tasks;

[Category(TestCategory.Compiler)]
public class NvccOutputParserTests
{
    static NvccOutputParserTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    private static bool HasRegisterSpill(string output, string error, out string errorMessage) =>
        NvccOutputParser.HasRegisterSpill(output, error, out errorMessage);

    [Fact]
    public void HasRegisterSpill_ZeroBytesSpill_ReturnsFalse()
    {
        var output = "some random output\ncompilation success";
        var error = "some ptxas info : 0 bytes spill";

        var hasSpill = HasRegisterSpill(output, error, out var errorMessage);

        Assert.False(hasSpill);
        Assert.Empty(errorMessage);
    }

    [Fact]
    public void HasRegisterSpill_SpillInErrorStream_ReportsTheSpill()
    {
        var output = "";
        var error = "ptxas warning : 10 bytes spill\nFunction properties for _Z3foo";

        var hasSpill = HasRegisterSpill(output, error, out var errorMessage);

        Assert.True(hasSpill);
        Assert.Contains("Register spill detected", errorMessage);
        Assert.Contains("10 bytes spill", errorMessage);
    }

    [Fact]
    public void HasRegisterSpill_SpillInOutputStream_ReportsTheSpill()
    {
        var output = "Function properties for _Z3bar\nptxas info : 4 bytes spill";
        var error = "";

        var hasSpill = HasRegisterSpill(output, error, out var errorMessage);

        Assert.True(hasSpill);
        Assert.Contains("Register spill detected", errorMessage);
        Assert.Contains("4 bytes spill", errorMessage);
    }

    [Fact]
    public void ExtractWarnings_EdgUnusedVariableAndLabel_ReturnsStructuredWarnings()
    {
        var output = """
            C:\temp\kernel.g.cu(102): warning #550-D: variable "dummy" was set but never used
            C:\temp\kernel.g.cu(527): warning #177-D: label "__curius_iter_end_1" was declared but never referenced
            """;
        var warnings = NvccOutputParser.ExtractWarnings(output, "");

        Assert.Equal(2, warnings.Count);
        Assert.Equal(@"C:\temp\kernel.g.cu", warnings[0].File);
        Assert.Equal(102, warnings[0].Line);
        Assert.Equal("550-D", warnings[0].Code);
        Assert.Contains("variable \"dummy\" was set but never used", warnings[0].Message);
        Assert.Equal(@"C:\temp\kernel.g.cu", warnings[1].File);
        Assert.Equal(527, warnings[1].Line);
        Assert.Equal("177-D", warnings[1].Code);
        Assert.Contains("label \"__curius_iter_end_1\" was declared but never referenced", warnings[1].Message);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void HasRegisterSpill_ListedKernel_SuppressesOnlyThatKernel()
    {
        var cuContent = """
            // curius:suppress CURI5001 __curius_k_SuppressedKernel
            extern "C" __global__ void __curius_k_SuppressedKernel(int* a) {}
            extern "C" __global__ void __curius_k_UnsuppressedKernel(int* b) {}
            """;
        var suppressed = SpillSuppression.ReadSuppressedFunctions(cuContent);

        var suppressedOnlyOutput = """
            ptxas warning : Registers are spilled to local memory in function '__curius_k_SuppressedKernel', 12 bytes spill stores, 12 bytes spill loads
            ptxas info    : Function properties for __curius_k_SuppressedKernel
                16 bytes stack frame, 12 bytes spill stores, 12 bytes spill loads
            """;
        Assert.False(NvccOutputParser.HasRegisterSpill(suppressedOnlyOutput, "", out _, suppressed));

        var mixedOutput = suppressedOnlyOutput + "\n" + """
            ptxas warning : Registers are spilled to local memory in function '__curius_k_UnsuppressedKernel', 8 bytes spill stores, 8 bytes spill loads
            ptxas info    : Function properties for __curius_k_UnsuppressedKernel
                8 bytes stack frame, 8 bytes spill stores, 8 bytes spill loads
            """;
        Assert.True(NvccOutputParser.HasRegisterSpill(mixedOutput, "", out var errorMessage, suppressed));
        Assert.Contains("__curius_k_UnsuppressedKernel", errorMessage);
        Assert.DoesNotContain("__curius_k_SuppressedKernel", errorMessage);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    // A kernel whose name starts with a listed name is another kernel
    [InlineData("ptxas info    : Function properties for __curius_k_FooBar", false)]
    [InlineData("ptxas info    : Function properties for __curius_k_Foo", true)]
    [InlineData("ptxas warning : Registers are spilled to local memory in function '__curius_k_FooBar', 8 B", false)]
    // A device function is named in its mangled form: the identifier is the <length> characters after _Z<length>
    [InlineData("ptxas info    : Function properties for _Z18__curius_fn_Helperi", true)]
    [InlineData("ptxas info    : Function properties for _Z23__curius_fn_HelperOtherii", false)]
    [InlineData("ptxas info    : Function properties for _ZL18__curius_fn_Helperv", true)]
    // The lambda of a local function is a local entity of the function that encloses it
    [InlineData("ptxas info    : Function properties for _ZZ14__curius_k_Foo11CuriusArrayIiEjENKUliE_clEi", true)]
    [InlineData(
        "ptxas info    : Function properties for _ZZZ14__curius_k_Foo11CuriusArrayIiEjENKUliE_clEiENKUliE_clEi",
        true
    )]
    [InlineData("ptxas info    : Function properties for _ZZ17__curius_k_FooBar11CuriusArrayIiEjENKUliE_clEi", false)]
    [InlineData("ptxas warning : Stack size for entry function '__curius_k_Foo' cannot be determined", true)]
    // A line that names no function
    [InlineData("    8 bytes stack frame, 8 bytes spill stores, 8 bytes spill loads", false)]
    public void IsSuppressed_FunctionOfThePtxasLine_ComparesTheWholeName(string line, bool expected)
    {
        var suppressed = SpillSuppression.ReadSuppressedFunctions(
            "// curius:suppress CURI5001 __curius_k_Foo __curius_fn_Helper\n");

        Assert.Equal(expected, SpillSuppression.IsSuppressed(line, suppressed));
    }

    private const string SpilledIn = "ptxas warning : Registers are spilled to local memory in function '";
    private const string SpillBytes = "', 12 bytes spill stores, 12 bytes spill loads";
    private const string PropertiesFor = "ptxas info    : Function properties for ";

    // Lines of nvcc 13.4 (sm_75) for the functions Curius emits: a device function (overloads), a constructor, a
    // conversion, the lambdas inside them and inside a kernel's local function, and a property getter, which is a
    // member of the struct and so a nested name
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SpilledIn + "_Z39__curius_fn_SpillProbe__Kernels__Fib_o0i" + SpillBytes, true)]
    [InlineData(SpilledIn + "_Z39__curius_fn_SpillProbe__Kernels__Fib_o1x" + SpillBytes, false)]
    [InlineData(SpilledIn + "_Z27__curius_ctor_SpillProbe__Wi" + SpillBytes, true)]
    [InlineData(PropertiesFor + "_Z39__curius_fn_SpillProbe__W__op_uImplicit25__curius_ty_SpillProbe__W", true)]
    [InlineData(SpilledIn + "_ZZ39__curius_fn_SpillProbe__Kernels__Fib_o0iENKUlvE_clEv" + SpillBytes, true)]
    [InlineData(
        SpilledIn + "_ZZ38__curius_k_SpillProbe__Kernels__KLocal11CuriusArrayIiEjENKUlRT_iE_clIS3_EEiS2_i" + SpillBytes,
        true
    )]
    [InlineData(
        SpilledIn + "_ZZZ38__curius_k_SpillProbe__Kernels__KLocal11CuriusArrayIiEjENKUlRT_iE_clIS3_EEiS2_i" +
        "ENKUliE_clEi" + SpillBytes,
        true
    )]
    [InlineData(PropertiesFor + "_ZN25__curius_ty_SpillProbe__W16__curius_mb_PropEv", false)]
    [InlineData(SpilledIn + "_ZZN25__curius_ty_SpillProbe__W16__curius_mb_PropEvENKUlvE_clEv" + SpillBytes, false)]
    public void IsSuppressed_PtxasLineOfAnEmittedFunction_MatchesOnlyAFreeFunctionOrItsLocalEntity(string line,
        bool expected)
    {
        // The type and member names of the getter are listed too: a nested name is still never matched
        var suppressed = SpillSuppression.ReadSuppressedFunctions(
            "// curius:suppress CURI5001 __curius_fn_SpillProbe__Kernels__Fib_o0 __curius_ctor_SpillProbe__W " +
            "__curius_fn_SpillProbe__W__op_uImplicit __curius_k_SpillProbe__Kernels__KLocal " +
            "__curius_ty_SpillProbe__W __curius_mb_Prop\n");

        Assert.Equal(expected, SpillSuppression.IsSuppressed(line, suppressed));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    // No line, or a line without names (the marker the generator wrote before it listed names), suppresses nothing
    [InlineData("extern \"C\" __global__ void __curius_k_Foo(int* a) {}\n")]
    [InlineData("// curius:suppress CURI5001\nextern \"C\" __global__ void __curius_k_Foo(int* a) {}\n")]
    public void ReadSuppressedFunctions_NoNamesListed_SuppressesNothing(string cuContent)
    {
        var suppressed = SpillSuppression.ReadSuppressedFunctions(cuContent);

        Assert.Empty(suppressed);
        Assert.False(
            SpillSuppression.IsSuppressed("ptxas info    : Function properties for __curius_k_Foo", suppressed)
        );
    }

    // #695: ptxas stops an entry function above 48 KB of static shared memory; Curius adds the way out
    [Fact]
    public void TryFindSharedMemoryOverflow_PtxasError_ReturnsEntryAndSizes()
    {
        var error = "ptxas error   : Entry function '_Z12K695Fill_Kernel' uses too much shared data (0x10004 bytes, 0xc000 max)";

        var found = NvccOutputParser.TryFindSharedMemoryOverflow("noise\n" + error, out var entry, out var used,
            out var max);

        Assert.True(found);
        Assert.Equal("_Z12K695Fill_Kernel", entry);
        Assert.Equal(0x10004, used);
        Assert.Equal(0xc000, max);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ptxas info    : Used 16 registers, 49156 bytes smem")]
    [InlineData("ptxas error   : Entry function 'k' uses too much shared data (0xZZ bytes, 0xc000 max)")]
    public void TryFindSharedMemoryOverflow_OtherText_ReturnsFalse(string text)
    {
        Assert.False(NvccOutputParser.TryFindSharedMemoryOverflow(text, out _, out _, out _));
    }
}
