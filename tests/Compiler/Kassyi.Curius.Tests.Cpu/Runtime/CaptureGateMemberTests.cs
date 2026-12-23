#nullable enable
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>
/// Every public member of GpuMath with a body has a line in <c>CaptureMembers.txt</c>, which says what it does while
/// the user captures the workspace stream. The tests of GpuMath compare the lines of the members that enqueue or read
/// with their table of calls (<c>CaptureGateTable</c>), so a new public member cannot stay untested by accident.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class CaptureGateMemberTests
{
    private static readonly string[] s_gated = ["recorded", "refused", "either"];

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void PublicMembersOfGpuMath_AreTheMembersOfTheList()
    {
        // mutant: a public method added to GpuBigIntMath without a line in the list
        var sources = SourceFiles().Select(File.ReadAllText).ToArray();
        var members = Scan(sources).Select(static member => member.Name).ToHashSet();
        var listed = List().Select(static line => line.Name).ToArray();

        Assert.NotEmpty(members);
        Assert.Equal(listed.Length, listed.Distinct().Count());
        Assert.Empty(members.Except(listed));
        Assert.Empty(listed.Except(members));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void MembersThatUseTheGate_AreListedWithTheirOutcome()
    {
        // mutant: the line of a member that calls CaptureGate.Run changed to "other"
        var kinds = List().ToDictionary(static line => line.Name, static line => line.Kind);
        Assert.All(kinds.Values, static kind => Assert.Contains(kind, s_gated.Append("other")));
        var gated = Scan(SourceFiles().Select(File.ReadAllText).ToArray()).Where(static member => member.UsesGate).ToArray();

        Assert.NotEmpty(gated);
        Assert.Empty(gated.Where(member => !s_gated.Contains(kinds[member.Name])).Select(static member => member.Name));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Scan_MembersOfEveryKind_FindsThePublicOnesWithABody()
    {
        const string Source = """
            public interface IOuter { void Declared(); void Default() { } internal void Hidden() { } }
            public interface INumber<T> { static abstract T operator +(T a, T b); }
            internal interface IInner { void Only(); }
            public class C : IOuter, IInner, INumber<C>
            {
                public C(int a) { }
                public int Auto { get; set; }
                public int Computed => 1;
                public int this[int i] => i;
                public static C operator +(C a, C b) => CaptureGate.Run(a, b);
                static C INumber<C>.operator +(C a, C b) => a;
                public static implicit operator int(C a) => 0;
                void IOuter.Declared() { }
                void IOuter.Hidden() { }
                void IInner.Only() { }
                private void Private() { }
                public struct Nested { public void M(ref int a, string b) { } }
                private struct Unseen { public void M() { } }
            }
            public static class E { extension(C c) { public int Length() => 1; } }
            internal class D { public void M() { } }
            """;

        Assert.Equal(
        [
            ("IOuter.Default()", false), ("C.new(int)", false), ("C.Computed", false), ("C.this[]", false),
            ("C.+(C, C)", true), ("C.INumber<C>.+(C, C)", false), ("C.to int(C)", false), ("C.Declared()", false), ("C.Nested.M(int, string)", false),
            ("E.Length()", false)
        ], Scan([Source]));
    }

    private static IEnumerable<(string Kind, string Name)> List()
    {
        var path = RepositoryPaths.Combine("tests", "Stdlib", "Kassyi.Curius.Stdlib.GpuMath.Tests", "BigNum", "TestData",
            "CaptureMembers.txt");
        return File.ReadAllLines(path)
            .Where(static line => line.Length > 0 && line[0] != '#')
            .Select(static line => line.Split(' ', 2))
            .Select(static parts => (parts[0], parts[1]));
    }

    private static IEnumerable<string> SourceFiles()
    {
        var root = RepositoryPaths.Combine("src", "Stdlib", "Kassyi.Curius.Stdlib.GpuMath");
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar)
                .Any(static part => part is "obj" or "bin"))
            .Where(static path => !path.EndsWith(".cu.cs", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
    }

    private static IEnumerable<(string Name, bool UsesGate)> Scan(IReadOnlyList<string> sources)
    {
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var members = sources
            .SelectMany(source => CSharpSyntaxTree.ParseText(source, options).GetRoot().DescendantNodes())
            .OfType<MemberDeclarationSyntax>()
            .Where(static member => member is not (BaseTypeDeclarationSyntax or BaseNamespaceDeclarationSyntax or
                DelegateDeclarationSyntax or BaseFieldDeclarationSyntax or EnumMemberDeclarationSyntax))
            .ToArray();
        var hidden = members
            .Where(static member => member.Parent is InterfaceDeclarationSyntax type &&
                (member.Modifiers.Any(SyntaxKind.InternalKeyword) || !type.Modifiers.Any(SyntaxKind.PublicKeyword)))
            .Select(static member => ((InterfaceDeclarationSyntax)member.Parent!).Identifier.ValueText + "." + // checked
                NameOf(member))
            .ToHashSet();
        return members
            .Where(member => HasBody(member) && IsPublic(member, hidden))
            .Select(static member => (Type: TypeOf(member), Member: member))
            .Where(static found => found.Type is not null)
            .Select(static found => (found.Type + "." + NameOf(found.Member), UsesGate(found.Member)));
    }

    private static bool UsesGate(MemberDeclarationSyntax member) =>
        member.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Any(static name => name.Identifier.ValueText == "CaptureGate");

    private static bool HasBody(MemberDeclarationSyntax member) => member switch
    {
        BaseMethodDeclarationSyntax method => method.Body is not null || method.ExpressionBody is not null,
        PropertyDeclarationSyntax { ExpressionBody: not null } => true,
        IndexerDeclarationSyntax { ExpressionBody: not null } => true,
        BasePropertyDeclarationSyntax { AccessorList: { } list } =>
            list.Accessors.Any(static accessor => accessor.Body is not null || accessor.ExpressionBody is not null),
        _ => throw new NotSupportedException(member.Kind().ToString())
    };

    private static bool IsPublic(MemberDeclarationSyntax member, HashSet<string> hidden)
    {
        var explicitInterface = member switch
        {
            MethodDeclarationSyntax method => method.ExplicitInterfaceSpecifier,
            OperatorDeclarationSyntax op => op.ExplicitInterfaceSpecifier,
            ConversionOperatorDeclarationSyntax conversion => conversion.ExplicitInterfaceSpecifier,
            BasePropertyDeclarationSyntax property => property.ExplicitInterfaceSpecifier,
            _ => null
        };
        if (explicitInterface is not null)
        {
            return !hidden.Contains(explicitInterface.Name + "." + NameOf(member));
        }

        return member.Modifiers.Any(SyntaxKind.PublicKeyword) ||
               (member.Parent is InterfaceDeclarationSyntax && !member.Modifiers.Any(SyntaxKind.InternalKeyword) &&
                !member.Modifiers.Any(SyntaxKind.PrivateKeyword));
    }

    // The name with the types it is nested in, or null when one of them is not public
    private static string? TypeOf(MemberDeclarationSyntax member)
    {
        string? name = null;
        for (var node = member.Parent; node is not null; node = node.Parent)
        {
            if (node is ExtensionBlockDeclarationSyntax || node is not BaseTypeDeclarationSyntax type)
            {
                continue;
            }

            if (!type.Modifiers.Any(SyntaxKind.PublicKeyword))
            {
                return null;
            }

            name = type.Identifier.ValueText + (name is null ? "" : "." + name);
        }

        return name;
    }

    // The parameter types without ref, in and out, as the list and CaptureGateTable write them
    private static string NameOf(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax method => method.Identifier.ValueText + Parameters(method.ParameterList),
        ConstructorDeclarationSyntax constructor => "new" + Parameters(constructor.ParameterList),
        // A type may have a public operator of the same parameters beside the one it implements for the interface
        OperatorDeclarationSyntax op => op.ExplicitInterfaceSpecifier + op.OperatorToken.ValueText +
                                        Parameters(op.ParameterList),
        ConversionOperatorDeclarationSyntax conversion =>
            "to " + conversion.Type + Parameters(conversion.ParameterList),
        DestructorDeclarationSyntax => "~",
        PropertyDeclarationSyntax property => property.Identifier.ValueText,
        IndexerDeclarationSyntax => "this[]",
        _ => throw new NotSupportedException(member.Kind().ToString())
    };

    private static string Parameters(ParameterListSyntax list) =>
        "(" + string.Join(", ", list.Parameters.Select(static parameter => parameter.Type?.ToString() ?? "")) + ")";
}
