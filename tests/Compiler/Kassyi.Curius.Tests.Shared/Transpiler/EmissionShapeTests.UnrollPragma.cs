using System.Text.RegularExpressions;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

// Where Gpu.Hint.Unroll writes #pragma unroll (TestCases/Transpiler/Emission/UnrollPragmaKernels.cu.cs): clang accepts
// the pragma only when the loop keyword follows it directly
public partial class EmissionShapeTests
{
    // After the label, the declarations of the condition and the active mask statements, right before the keyword; a
    // hint in a switch section included
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "LabeledLoopsKernel", 5)]
    [InlineData("Cuda", "LabeledLoopsKernel", 5)]
    [InlineData("Cpu", "PreludeLoopsKernel", 3)]
    [InlineData("Cuda", "PreludeLoopsKernel", 3)]
    [InlineData("Cpu", "SwitchSectionKernel", 2)]
    [InlineData("Cuda", "SwitchSectionKernel", 2)]
    [InlineData("Cpu", "LocalFunctionAfterLoopKernel", 1)]
    [InlineData("Cuda", "LocalFunctionAfterLoopKernel", 1)]
    [InlineData("Cpu", "LocalFunctionInSwitchSectionKernel", 1)]
    [InlineData("Cuda", "LocalFunctionInSwitchSectionKernel", 1)]
    [InlineData("Cpu", "HintInLocalFunctionKernel", 3)]
    [InlineData("Cuda", "HintInLocalFunctionKernel", 3)]
    [InlineData("Cpu", "HintInSwitchSectionLocalFunctionKernel", 2)]
    [InlineData("Cuda", "HintInSwitchSectionLocalFunctionKernel", 2)]
    public void UnrollPragma_IsFollowedByTheLoopKeyword(string dialect, string kernel, int hints)
    {
        AssertPragmasLeadLoops(KernelSource(Generate("UnrollPragmaKernels", dialect), kernel), hints);
    }

    // A loop of a Gpu.SyncGrid body is written from a rewritten copy when it returns or moves an out variable
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UnrollPragma_LoopRewrittenInASyncGridBody_KeepsItsPragma()
    {
        var source = KernelSource(Generate("UnrollPragmaSyncGridKernels", "Cuda"), "RewrittenLoopsKernel");

        AssertPragmasLeadLoops(source, 3);
        Assert.Matches(@"(?m)^#pragma unroll 61\nfor\(", source);
        Assert.Matches(@"(?m)^#pragma unroll 62\nwhile\(", source);
        Assert.Matches(@"(?m)^#pragma unroll 63\ndo\n", source);
    }

    private static void AssertPragmasLeadLoops(string source, int hints)
    {
        var pragmas = 0;
        var followsPragma = false;
        foreach (var rawLine in source.AsSpan().EnumerateLines())
        {
            var line = rawLine.Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            if (followsPragma)
            {
                Assert.Matches(UnrollLoopKeywordRegex(), line.ToString());
            }

            followsPragma = line.StartsWith("#pragma unroll", StringComparison.Ordinal);
            if (followsPragma)
            {
                pragmas++;
            }
        }

        Assert.False(followsPragma, "The pragma ends the kernel.");
        Assert.Equal(hints, pragmas);
    }

    // The label and the declaration of the out variable stay before the pragma
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void UnrollPragma_LabelAndConditionDeclarationComeFirst(string dialect)
    {
        var source = KernelSource(Generate("UnrollPragmaKernels", dialect), "LabeledLoopsKernel");

        Assert.Matches(@"(?m)^__curius_id_\d+_outerFor:;?\n#pragma unroll\nfor\(", source);
        Assert.Matches(@"(?m)^__curius_id_\d+_outerWhile:;?\n#pragma unroll 2\nwhile\(", source);
        Assert.Matches(@"(?m)^__curius_id_\d+_outerDo:;?\n#pragma unroll\ndo\n", source);
        Assert.Matches(@"(?m)^int __curius_id_\d+_next;\n#pragma unroll\nwhile\(", source);
    }

    // Each loop has the factor of its own hint, told by its bound, also when the local functions of the loop body are
    // written between the hint and the loop
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "HintInLocalFunctionKernel", new[] { 31, 4, 32, 5, 33, 6 })]
    [InlineData("Cuda", "HintInLocalFunctionKernel", new[] { 31, 4, 32, 5, 33, 6 })]
    [InlineData("Cpu", "HintInSwitchSectionLocalFunctionKernel", new[] { 41, 4, 42, 5 })]
    [InlineData("Cuda", "HintInSwitchSectionLocalFunctionKernel", new[] { 41, 4, 42, 5 })]
    public void UnrollPragma_HintInLocalFunction_EachLoopKeepsItsOwnFactor(string dialect, string kernel,
        int[] factorsAndBounds)
    {
        var source = KernelSource(Generate("UnrollPragmaKernels", dialect), kernel);

        for (var i = 0; i < factorsAndBounds.Length; i += 2)
        {
            Assert.Matches(
                $@"(?m)^#pragma unroll {factorsAndBounds[i]}\nfor\([^;\n]*;[^;\n]*<{factorsAndBounds[i + 1]};",
                source);
        }
    }

    // A hint that no loop follows fails the kernel: CURI0017 replaces the whole body, loops included
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void UnrollPragma_HintWithoutFollowingLoop_FailsTheKernel(string dialect)
    {
        // Not Generate: it requires that no #error is written, and CURI0017 is written as one
        var generated = string.Join(
            "\n",
            GenerateTrees("UnrollPragmaMisplacedKernels", dialect).Select(static t => t.GetText().ToString()));
        var source = KernelSource(generated.Replace("\r\n", "\n", StringComparison.Ordinal), "HintBeforeIfKernel");

        Assert.Contains("CURI0017", source, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^(for|while|do)\b")]
    private static partial Regex UnrollLoopKeywordRegex();
}
