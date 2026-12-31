#nullable enable
using System.Text;
using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// The two walks of <c>TypeArgumentMembers</c>: the one over the definitions, which takes over when the constructions
/// are too many, finds every member that the one over the constructions finds.
/// </summary>
[Category(TestCategory.Compiler)]
public class TypeArgumentMembersTests
{
    // The walks below need at most 50 MB. One that writes out the names of a type needs gigabytes
    private const long MaxAllocated = 128 * 1024 * 1024;

    private static (ImmutableArray<ManagedMemberUse>.Builder Uses, ImmutableArray<CalleeSite>.Builder Calls) ListOwnUses(
        BlockSyntax? block, ArrowExpressionClauseSyntax? arrow, Compilation compilation)
    {
        SyntaxNode? body = block is null ? arrow?.Expression : block;
        Assert.NotNull(body);
        var calls = ImmutableArray.CreateBuilder<CalleeSite>();
        DirectCallees.AddBodyCalls([body], TypeArgumentMap.None, compilation, calls);
        var uses = ImmutableArray.CreateBuilder<ManagedMemberUse>();
        foreach (var call in calls)
        {
            if (call.Callee.MethodKind != MethodKind.LocalFunction)
            {
                uses.Add(new ManagedMemberUse(call.Callee.GetConstructedReducedFrom() ?? call.Callee,
                    ManagedMemberUseKind.Other, call.Site));
            }
        }

        return (uses, calls);
    }

    private static HashSet<(int Site, IMethodSymbol Definition)> Find(BlockSyntax? block,
        ArrowExpressionClauseSyntax? arrow, Compilation compilation, int budget)
    {
        var (uses, calls) = ListOwnUses(block, arrow, compilation);
        var own = uses.Count;
        TypeArgumentMembers.AddTo(uses, calls, compilation, budget);
        return uses.Skip(own)
            .Where(static use => use.Kind != ManagedMemberUseKind.Endless)
            .Select(static use => (use.Site.SpanStart, use.Definition))
            .ToHashSet();
    }

    // The getter of the property K of the struct Last
    private static bool IsKOfLast((int Site, IMethodSymbol Definition) member) =>
        member.Definition is { ContainingType.Name: "Last", AssociatedSymbol.Name: "K" };

    // mutant: TypeArgumentMembers.cs:Follow without `AddArgumentsOf(type)`
    // mutant: TypeArgumentMembers.cs:AddStruct without the targets
    // mutant: TypeArgumentMembers.cs:AddArgument without `AddArgumentsOf(named)`
    // mutant: TypeArgumentMembers.cs:AddArgument does not hand on the structs that the source has already
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("HiddenForms.cu.cs")]
    [InlineData("HostMembers.cu.cs")]
    [InlineData("EndlessTypeArguments.cu.txt")]
    [InlineData("TypeArgumentFlow.cu.cs")]
    public void DefinitionWalk_OfAnyBody_FindsWhatTheConstructionsRun(string testCase)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase($"Analyzers/ManagedMemberCopy_{testCase}"));
        var found = 0;
        foreach (var method in compilation.SyntaxTrees.First().GetRoot().DescendantNodes()
                     .OfType<MethodDeclarationSyntax>())
        {
            if (method.Body is null && method.ExpressionBody is null)
            {
                continue;
            }

            var constructions = Find(method.Body, method.ExpressionBody, compilation, int.MaxValue);
            var definitions = Find(method.Body, method.ExpressionBody, compilation, 0);

            Assert.Superset(constructions, definitions);
            found += constructions.Count;
        }

        // The case reaches the walks at all
        Assert.True(found > 0);
    }

    // Each level doubles the length of its type argument, so the names of the last one have 2^depth parts
    // [WHY] A generated source, not a file: CodeQL would not end on it (ManagedMemberCopy_ManyTypeArguments.cu.txt)
    private static string CreateChain(string argument, string constraint, int depth)
    {
        var source = new StringBuilder("""
            using Kassyi.Curius.Core;
            public interface IMark { int K { get; } }
            public interface INames<T> : IMark where T : struct, IMark { int IMark.K => 3; }
            public struct Last : IMark { public int K => 4; }
            public struct Holder<T> where T : struct, IMark { public int Next => 5; }
            public struct Both<T0, T1> { public int V; }
            public struct Outer<T> { public struct Inner { public int V; } }

            """);
        for (var i = 0; i < depth; i++)
        {
            var next = i + 1 < depth ? $"Level{i + 1}<Both<{argument}, {argument}>>" : "Last";
            source.Append($"public unsafe struct Level{i}<T> : INames<{next}> {constraint} {{ public int V; }}\n");
        }

        return source.Append("public static class C { public static int M() => default(Holder<Level0<int>>).Next; }")
            .ToString();
    }

    public static TheoryData<string, int> FormsAndDepths()
    {
        var data = new TheoryData<string, int>();
        foreach (var argument in (string[])["T", "T[]", "T[,]", "T[][]", "T*[]", "delegate*<T, T>[]", "(T, T)", "T?",
                     "Both<T, T>", "Outer<T>.Inner"])
        {
            foreach (var depth in (int[])[4, 12, 22])
            {
                data.Add(argument, depth);
            }
        }

        return data;
    }

    // Every kind of type argument that can hide a long name, below the budget and far beyond it. The last member of the
    // chain is found in each case, and the memory shows that the length of the names does not count
    // mutant: TypeArgumentMembers.cs:CountNames counts one name for an array
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(FormsAndDepths))]
    public void AddTo_EachFormOfTypeArgument_IsBoundedByTheDefinitions(string argument, int depth)
    {
        var compilation = RoslynTestUtility.CreateCompilation(CreateChain(argument,
            argument switch
            {
                "T*[]" => "where T : unmanaged",
                "T?" => "where T : struct",
                _ => ""
            }, depth));
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var method = compilation.SyntaxTrees.First().GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single();

        var (found, allocated) = Measure(method, compilation);

        Assert.Contains(found, IsKOfLast);
        Assert.InRange(allocated, 0, MaxAllocated);
    }

    // 6! = 720 constructions of one type, all inside the budget, and an interface with 10 members: a walk that looks at a
    // type again for each member that it found there does 10 times the work, more than the budget
    // mutant: TypeArgumentMembers.cs:TryAddOf does not remember the types that it has walked
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AddTo_InterfaceWithManyMembers_LooksAtEachTypeOnce()
    {
        var members = Enumerable.Range(0, 10).ToArray();
        var compilation = RoslynTestUtility.CreateCompilation($$"""
            public interface IMany { {{string.Concat(members.Select(static i => $"int K{i} {{ get; }} "))}} }
            public interface IOrders<T0, T1> : IMany where T0 : struct, IMany where T1 : struct, IMany
            {
                {{string.Concat(members.Select(static i => $"int IMany.K{i} => {i}; "))}}
            }
            public struct Orders<A, B, C, D, E, F> : IOrders<Orders<B, C, D, E, F, A>, Orders<B, A, C, D, E, F>>;
            public struct Holder<T> where T : struct, IMany { public int Next => 5; }
            public static class Body
            {
                public static int M() => default(Holder<Orders<int, byte, short, long, uint, ushort>>).Next;
            }
            """);
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var method = compilation.SyntaxTrees.First().GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single();

        // 11: the 10 members, and the constructor that the constraint to struct lets the holder run. When the budget runs
        // out, the walk over the definitions finds each of them once
        Assert.Equal(720 * 11, CountUses(method, compilation));
    }

    // The names of a type argument count whatever form holds them: one more level at least doubles them
    // [WHY] A tuple names its element twice, so a level makes 4 times the names: 10 levels would be a source of 8 MB
    // mutant: TypeArgumentMembers.cs:CountNames counts one name for an array, a pointer or a function pointer
    // mutant: TypeArgumentMembers.cs:CountNames without the containing type
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("{0}", 10)]
    [InlineData("{0}[]", 10)]
    [InlineData("{0}[,]", 10)]
    [InlineData("{0}[][]", 10)]
    [InlineData("{0}*[]", 10)]
    [InlineData("delegate*<{0}, void>[]", 10)]
    [InlineData("delegate*<{0}>[]", 10)]
    [InlineData("({0}, {0})", 5)]
    [InlineData("{0}?", 10)]
    [InlineData("Outer<{0}>.Inner", 10)]
    public void CountNames_EachFormOfTypeArgument_CountsTheNamesInside(string argumentFormat, int depth)
    {
        const int MinNames = 1024;
        var type = "int";
        for (var i = 0; i < depth; i++)
        {
            var inner = string.Format(argumentFormat, type);
            type = $"Both<{inner}, {inner}>";
        }

        var compilation = RoslynTestUtility.CreateCompilation($$"""
            public struct Both<T0, T1> { public int V; }
            public struct Outer<T> { public struct Inner { public int V; } }
            public static unsafe class Body { public static {{type}}[] Field; }
            """);
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var field = Assert.IsAssignableFrom<IFieldSymbol>(
            compilation.GetTypeByMetadataName("Body")?.GetMembers("Field").Single());

        Assert.InRange(TypeArgumentMembers.CountNames(field.Type, int.MaxValue), MinNames, int.MaxValue);
        Assert.InRange(TypeArgumentMembers.CountNames(field.Type, 100), 100, int.MaxValue);
    }

    private static int CountUses(MethodDeclarationSyntax method, Compilation compilation)
    {
        var (uses, calls) = ListOwnUses(method.Body, method.ExpressionBody, compilation);
        var own = uses.Count;
        TypeArgumentMembers.AddTo(uses, calls, compilation);
        return uses.Count - own;
    }

    // [WHY] Not the time, which depends on what else the machine runs
    private static (HashSet<(int Site, IMethodSymbol Definition)> Found, long Allocated) Measure(
        MethodDeclarationSyntax method, Compilation compilation)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var found = Find(method.Body, method.ExpressionBody, compilation, TypeArgumentMembers.ConstructionBudget);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        return (found, allocated);
    }

    // A struct in the type arguments counts only where a constraint lets its member run
    // mutant: TypeArgumentMembers.cs:AddStruct without the check of a reached owner
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void DefinitionWalk_OfTypeWithoutReachedMember_AddsNothing()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Analyzers/ManagedMemberCopy_TypeArgumentFlow.cu.cs"));
        var method = compilation.SyntaxTrees.First().GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single(static m => m.Identifier.Text == "Unreached");

        var definitions = Find(method.Body, method.ExpressionBody, compilation, 0);

        Assert.DoesNotContain(definitions, IsKOfLast);
    }
}
