#nullable enable
namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// An array of arrays that device code builds lives in the C++ stack of the function that builds it, so it cannot be
/// returned, and its length must be a constant: both are diagnosed instead of leaving a dangling or unsized array.
/// </summary>
[Category(TestCategory.Compiler)]
public class LocalJaggedEscapeDiagnosticsTests
{
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LocalJagged_ReturnedOrNonConstantRows_IsDiagnosed(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync("Diagnostics/LocalJaggedEscape.cs", dialect);

        var reported = diagnostics
            .Where(static d => d.Origin == DiagnosticOrigin.Analyzer &&
                               d.Id is "CURI0004" or "CURI0091" or "CURI0003" or "CURI0001")
            .OrderBy(static d => d.StartLine)
            .ThenBy(static d => d.StartColumn)
            .Select(static d => (d.Id, d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
            .ToList();
        Assert.Equal(
            [
                ("CURI0004", 8, 27, 8, 31),
                ("CURI0091", 8, 82, 8, 83),
                ("CURI0003", 14, 92, 14, 93),
                ("CURI0001", 17, 62, 17, 74),
                ("CURI0091", 23, 118, 23, 131)
            ],
            reported);
    }
}
