using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// Guards that a form in <c>provisional.yml</c> is really stopped, that a test shows it, and that the list does not grow
/// without a decision.
/// </summary>
[Category(TestCategory.Compiler)]
public class ProvisionalDiagnosticArchitectureTests
{
    // The list exists to be emptied. Lower this number when an entry is removed. Raise it only for a form that moves here
    // from diagnostics.yml, or after the maintainer agreed.
    private const int MaxEntries = 0;

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ProvisionalDiagnostics_Count_StaysAtTheAgreedNumber() =>
        Assert.Equal(MaxEntries, DiagnosticCatalogFile.ReadProvisional().Count);

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("src")]
    [InlineData("tests")]
    public void ProvisionalDiagnostics_EveryEntry_IsNamedInCode(string folder)
    {
        var names = DiagnosticCatalogFile.ReadProvisional().Select(static entry => entry.Name);

        var missing = FindUnnamed(names, EnumerateSources(folder));

        Assert.True(missing.Count == 0,
            $"No C# file under {folder}/ names these members of CuriusDiagnostics (src: the compiler never reports " +
            $"them, tests: no test expects them): {string.Join(", ", missing)}");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ProvisionalDiagnostics_DocumentationPage_ListsExactlyTheEntries()
    {
        const int IdStart = 2;
        var page = RepositoryPaths.Combine("docs", "spec", "en", "03_bcl_api", "diagnostics", "provisional.md");

        var listed = File.ReadLines(page)
            .Where(static line => line.StartsWith("| CTMP", StringComparison.Ordinal))
            .Select(static line => line[IdStart..line.IndexOf(' ', IdStart)]);

        Assert.Equal(DiagnosticCatalogFile.ReadProvisional().Select(static entry => entry.Id), listed);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FindUnnamed_CountsAMemberAccessOnly()
    {
        string[] sources =
        [
            "class A { object M() => CuriusDiagnostics.Reported; }",
            "// CuriusDiagnostics.InAComment\nclass B { string M() => \"CuriusDiagnostics.InAString\"; }",
            "class C { object M() => Other.OfAnotherType; }",
        ];

        var missing = FindUnnamed(["Reported", "InAComment", "InAString", "OfAnotherType"], sources);

        Assert.Equal(["InAComment", "InAString", "OfAnotherType"], missing);
    }

    private static List<string> FindUnnamed(IEnumerable<string> names, IEnumerable<string> sources)
    {
        var missing = names.ToList();
        foreach (var source in sources)
        {
            if (missing.Count == 0)
            {
                break;
            }

            if (!missing.Exists(name => source.Contains(name, StringComparison.Ordinal)))
            {
                continue;
            }

            var root = RoslynTestUtility.CreateCompilation(source).SyntaxTrees.First().GetRoot();
            foreach (var access in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
            {
                if (access.Expression is IdentifierNameSyntax { Identifier.ValueText: "CuriusDiagnostics" })
                {
                    missing.Remove(access.Name.Identifier.ValueText);
                }
            }
        }

        return missing;
    }

    private static IEnumerable<string> EnumerateSources(string folder)
    {
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(RepositoryPaths.Combine(folder), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{separator}bin{separator}") && !path.Contains($"{separator}obj{separator}"))
            .Select(File.ReadAllText);
    }
}
