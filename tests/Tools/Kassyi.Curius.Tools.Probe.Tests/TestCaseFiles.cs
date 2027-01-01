#nullable enable

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>Finds the case files under <c>TestCases/</c>, which are not compiled.</summary>
internal static class TestCaseFiles
{
    /// <summary>Returns the full path of <c>TestCases/{fileName}</c>.</summary>
    internal static string PathOf(string fileName) =>
        RepositoryPaths.Combine("tests", "Tools", "Kassyi.Curius.Tools.Probe.Tests", "TestCases", fileName);
}
