using static Kassyi.Curius.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// A <c>ref</c>, <c>out</c> or <c>in</c> to a member at an offset the alignment of its type does not divide (a field of
/// a packed struct) is CURI0003 at the member: the code behind the reference would read it with the type's own
/// alignment, CUDA error 716 (#877). A <c>byte</c> member, the packed struct itself and a member of an aligned struct
/// are not. An <c>in</c> argument that another operand of the call writes is one as well: C# reads the member in the
/// callee, after that write, and an aligned copy would not see it.
/// </summary>
[Category(TestCategory.Compiler)]
public class UnalignedReferenceDiagnosticsTests
{
    private const string Case = "Analyzers/UnalignedReference.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnalignedMember_PassedOrBoundByReference_ReportsCuri0003AtTheMember(string dialect)
    {
        // mutant: only the last field of the chain is asked (line 77)
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Case, dialect);

        Assert.Equal(
            [
                (Analyzer, 70, 63, 70, 76), // data[i].Value
                (Analyzer, 75, 19, 75, 32), // data[0].Value
                (Analyzer, 76, 17, 76, 30), // data[0].Value
                (Analyzer, 77, 19, 77, 38), // data[0].Inner.Value
                (Analyzer, 78, 19, 78, 35), // data[0].Cells[1]
                (Analyzer, 79, 19, 79, 42), // holders[0].Packed.Value
                (Analyzer, 80, 39, 80, 52), // data[0].Value
                (Analyzer, 81, 36, 81, 49), // data[0].Value
                (Analyzer, 87, 29, 87, 42), // data[0].Value
                (Analyzer, 89, 60, 89, 73), // data[1].Value
                (Analyzer, 91, 22, 91, 35), // data[2].Value
                (Analyzer, 98, 29, 98, 42), // data[0].Value
                (Analyzer, 105, 21, 105, 33), // data[0].Wide
                (Analyzer, 111, 19, 111, 30), // data->Value
                (Analyzer, 161, 25, 161, 38), // data[0].Value
                (Analyzer, 162, 22, 162, 35), // data[0].Value
                (Analyzer, 163, 50, 163, 63), // data[0].Value
                (Analyzer, 164, 19, 164, 38), // operands[0].Operand
                (Analyzer, 165, 43, 165, 62), // operands[0].Operand
                (Analyzer, 166, 9, 166, 28), // operands[0].Operand
                (Analyzer, 194, 26, 194, 39), // flags[0].Flag
                (Analyzer, 195, 26, 195, 39), // data[0].Value
                (Analyzer, 220, 19, 220, 31), // odd[1].First
                (Analyzer, 222, 19, 222, 26), // local.Y
                (Analyzer, 237, 19, 237, 39), // buffers[0].Values[1]
                (Analyzer, 238, 37, 238, 50), // data[0].Cells
            ],
            diagnostics.Ranges(CuriusDiagnostics.UnsupportedSyntax.Id));
    }
}
