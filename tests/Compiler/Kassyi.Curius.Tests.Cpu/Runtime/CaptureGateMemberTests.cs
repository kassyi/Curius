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
        var members = Scan(sources).Select(static member => member.Member).ToHashSet();
        var listed = List().Select(static line => line.Member).ToArray();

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
        var kinds = List().ToDictionary(static line => line.Member, static line => line.Kind);
        Assert.All(kinds.Values, static kind => Assert.Contains(kind, s_gated.Append("other")));
        var gated = Scan(SourceFiles().Select(File.ReadAllText).ToArray()).Where(static member => member.UsesGate).ToArray();

        Assert.NotEmpty(gated);
        Assert.Empty(gated.Where(member => !s_gated.Contains(kinds[member.Member])).Select(static member => member.Member));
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
            (Parse("IOuter.Default()"), false), (Parse("C.new(int)"), false), (Parse("C.Computed"), false),
            (Parse("C.this[]"), false), (Parse("C.+(C, C)"), true), (Parse("C.INumber<C>.+(C, C)"), false),
            (Parse("C.to int(C)"), false), (Parse("C.Declared()"), false), (Parse("C.Nested.M(int, string)"), false),
            (Parse("E.Length()"), false)
        ], Scan([Source]));
    }

    private static IEnumerable<(string Kind, ListedMember Member)> List()
    {
        var path = RepositoryPaths.Combine("tests", "Stdlib", "Kassyi.Curius.Stdlib.GpuMath.Tests", "BigNum", "TestData",
            "CaptureMembers.txt");
        return File.ReadAllLines(path)
            .Where(static line => line.Length > 0 && line[0] != '#')
            .Select(static line => line.Split(' ', 2))
            .Select(static parts => (parts[0], Parse(parts[1])));
    }

    // <name> or <name>(<type>, ...), as the list writes a member
    private static ListedMember Parse(string text)
    {
        var open = text.IndexOf('(', StringComparison.Ordinal);
        if (open < 0)
        {
            return new ListedMember(text, null);
        }

        Assert.Equal(')', text[^1]);
        var name = text[..open];
        if (open == text.Length - 2)
        {
            return new ListedMember(name, []);
        }

        // The types are parsed as the type arguments of a name, the one list of types without parameter names
        var types = Assert.IsType<GenericNameSyntax>(
            SyntaxFactory.ParseTypeName($"T<{text.AsSpan(open + 1, text.Length - open - 2)}>"));
        Assert.False(types.ContainsDiagnostics, text);
        return new ListedMember(name, [.. types.TypeArgumentList.Arguments]);
    }

    private static IEnumerable<string> SourceFiles()
    {
        var root = RepositoryPaths.Combine("src", "Stdlib", "Kassyi.Curius.Stdlib.GpuMath");
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(root, path)))
            .Where(static path => !path.EndsWith(".cu.cs", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
    }

    private static bool IsBuildOutput(string relativePath)
    {
        var path = relativePath.AsSpan();
        foreach (var part in path.Split(Path.DirectorySeparatorChar))
        {
            if (path[part] is "obj" or "bin")
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<(ListedMember Member, bool UsesGate)> Scan(IReadOnlyList<string> sources)
    {
        var options = new CSharpParseOptions(LanguageVersion.Preview);
#pragma warning disable RS0030 // Category 8: parses the source files of GpuMath, which are outside this compilation
        var members = sources
            .SelectMany(source => CSharpSyntaxTree.ParseText(source, options).GetRoot().DescendantNodes())
            .OfType<MemberDeclarationSyntax>()
            .Where(static member => member is not (BaseTypeDeclarationSyntax or BaseNamespaceDeclarationSyntax or
                DelegateDeclarationSyntax or BaseFieldDeclarationSyntax or EnumMemberDeclarationSyntax))
            .ToArray();
#pragma warning restore RS0030
        var hidden = members
            .Where(static member => member.Parent is InterfaceDeclarationSyntax type &&
                (member.Modifiers.Any(SyntaxKind.InternalKeyword) || !type.Modifiers.Any(SyntaxKind.PublicKeyword)))
            .Select(static member => new ListedMember(
                ((InterfaceDeclarationSyntax)member.Parent!).Identifier.ValueText + "." + NameOf(member), // checked above
                ParametersOf(member)))
            .ToHashSet();
        return members
            .Where(member => HasBody(member) && IsPublic(member, hidden))
            .Select(static member => (Type: TypeOf(member), Member: member))
            .Where(static found => found.Type is not null)
            .Select(static found => (
                new ListedMember(found.Type + "." + NameOf(found.Member), ParametersOf(found.Member)),
                UsesGate(found.Member)));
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

    private static bool IsPublic(MemberDeclarationSyntax member, HashSet<ListedMember> hidden)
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
            return !hidden.Contains(
                new ListedMember(explicitInterface.Name + "." + NameOf(member), ParametersOf(member)));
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

    // The name without the parameters, as the list and CaptureGateTable write it
    private static string NameOf(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax method => method.Identifier.ValueText,
        ConstructorDeclarationSyntax => "new",
        // A type may have a public operator of the same parameters beside the one it implements for the interface
        OperatorDeclarationSyntax op => op.ExplicitInterfaceSpecifier + op.OperatorToken.ValueText,
        ConversionOperatorDeclarationSyntax conversion => "to " + conversion.Type,
        DestructorDeclarationSyntax => "~",
        PropertyDeclarationSyntax property => property.Identifier.ValueText,
        IndexerDeclarationSyntax => "this[]",
        _ => throw new NotSupportedException(member.Kind().ToString())
    };

    // The parameter types without ref, in and out; null for a member that the list writes without parentheses
    private static TypeSyntax[]? ParametersOf(MemberDeclarationSyntax member) => member switch
    {
        DestructorDeclarationSyntax => null,
        BaseMethodDeclarationSyntax method =>
        [
            .. method.ParameterList.Parameters.Select(static parameter =>
                parameter.Type ?? throw new InvalidOperationException("A parameter of a member has a type"))
        ],
        BasePropertyDeclarationSyntax => null,
        _ => throw new NotSupportedException(member.Kind().ToString())
    };

    // A member by its name and the syntax of its parameter types, so that spacing does not matter
    private sealed class ListedMember(string name, TypeSyntax[]? types) : IEquatable<ListedMember>
    {
        private readonly string _name = name;
        private readonly TypeSyntax[]? _types = types;

        public bool Equals(ListedMember? other)
        {
            if (other is null || _name != other._name || _types?.Length != other._types?.Length)
            {
                return false;
            }

            return _types is null || other._types is null ||
                   _types.Zip(other._types).All(static pair => SyntaxFactory.AreEquivalent(pair.First, pair.Second));
        }

        public override bool Equals(object? obj) => Equals(obj as ListedMember);

        public override int GetHashCode() => HashCode.Combine(_name, _types?.Length);

        public override string ToString()
        {
#pragma warning disable RS0030 // Category 4: the message of a failed assertion names the member for a person to read
            var types = _types?.Select(static type => type.ToString());
#pragma warning restore RS0030
            return types is null ? _name : $"{_name}({string.Join(", ", types)})";
        }
    }
}
