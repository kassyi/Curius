using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// An indexer of a struct is a call of its accessor function. The uses that Curius does not write are CURI0003 at the use:
/// a write other than a simple assignment statement, an indexer that returns a reference or has a <c>params</c>
/// parameter, one with a parameter or a result of a reference type or of a type the device has no representation for, an assignment whose arguments and value
/// interfere, a read whose arguments interfere with each other and with its receiver (or the copy of it that C# takes first), and an indexer of a struct at an
/// unaligned offset of a packed struct, directly or through a pointer (its accessor would fault on CUDA).
/// </summary>
[Category(TestCategory.Compiler)]
public class StructIndexerDiagnosticsTests
{
    private const string Case = "Analyzers/StructIndexerUnsupported.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnsupportedUses_StructIndexer_ReportCuri0003AtTheUse(string dialect)
    {
        // mutant: a read leaves arguments that interfere with each other and with the receiver unsequenced (line 100)
        // mutant: LeavesArgumentsUnsequenced does not count the copy of the receiver as a read (the last two)
        // mutant: the alignment check does not follow a pointer member access (lines 114 and 115)
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Case, dialect);

        Assert.Equal(
            [
                (Analyzer, 34, 9, 34, 21),
                (Analyzer, 35, 9, 35, 16),
                (Analyzer, 36, 23, 36, 34),
                (Analyzer, 37, 21, 37, 31),
                (Analyzer, 38, 21, 38, 34),
                (Analyzer, 40, 9, 40, 22),
                (Analyzer, 56, 21, 56, 31),
                (Analyzer, 57, 21, 57, 29),
                (Analyzer, 70, 21, 70, 57),
                (Analyzer, 71, 26, 71, 40),
                (Analyzer, 85, 21, 85, 38),
                (Analyzer, 86, 9, 86, 26),
                (Analyzer, 100, 21, 100, 39),
                (Analyzer, 114, 21, 114, 37),
                (Analyzer, 115, 9, 115, 25),
                (Analyzer, 150, 72, 150, 103),
                (Analyzer, 159, 21, 159, 72),
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id));
    }
}
