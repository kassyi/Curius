#nullable enable
using System.IO;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Statements;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies the walks over the nodes of an IR tree on <c>(a + b) * c - d</c>, whose operand <c>a</c> is four levels
/// below the root, and that <see cref="IrNodeChildren.Of"/> names every kind of node of the compiler's sources: a kind
/// without a row throws instead of hiding what is below it.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrNodeChildrenTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DescendantsAndSelf_NestedOperators_ListsTheNodesInPreOrder() =>
        Assert.Equal(["(((a + b) * c) - d)", "((a + b) * c)", "(a + b)", "a", "b", "c", "d"],
            IrNodeChildren.DescendantsAndSelf(Nested()).Select(static node => IrPrinter.Print((IrExpression)node)));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Exists_MatchOnlyAtTheDeepestLevel_IsFound() =>
        Assert.True(IrNodeChildren.Exists(Nested(), static node => IsVariable(node, "a")));

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Exists_NoMatch_IsNotFound() =>
        Assert.False(IrNodeChildren.Exists(Nested(), static node => IsVariable(node, "e")));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Exists_SeveralMatches_StopsAtTheFirstInPreOrder()
    {
        var calls = 0;

        var found = IrNodeChildren.Exists(Nested(), node =>
        {
            calls++;
            return node is IrVariableReference;
        });

        // The three operators, then a; b, c and d are not looked at
        Assert.True(found);
        Assert.Equal(4, calls);
    }

    private static IrExpression Nested() => IrTestCases.Result(IrClassifierTests.Build("Nested"));

    private static bool IsVariable(IrNode node, string name) =>
        node is IrVariableReference reference && reference.Variable.Name == name;

    private static readonly string[] s_leafKinds =
    [
        "IrConstant", "IrDefaultValue", "IrDiscard", "IrInitializedObject", "IrVariableReference",
        "IrOpaqueExpression", "IrOpaqueStatement", "IrJump"
    ];

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Children_EveryConcreteNodeKind_HasAnArm()
    {
        var (withoutArm, leaves) = ArmsOfOf([]);

        Assert.Empty(withoutArm);
        Assert.Equal(s_leafKinds.Order(), leaves.Order());
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Children_KindAddedWithoutAnArm_IsNamed()
    {
        var extra = RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Shared", "TestCases", "Ir",
            "IrNodeChildrenExtraKind.cs");

        var (withoutArm, _) = ArmsOfOf([(extra, File.ReadAllText(extra))]);

        Assert.Equal(["IrUnlistedProbe"], withoutArm);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Children_UnlistedKind_Throws()
    {
        var unlisted = new UnlistedStatement(IrTestCases.BuildCase("InVariable").Body.Source);

        var thrown = Assert.Throws<InvalidOperationException>(() => IrNodeChildren.Of(unlisted));

        Assert.Contains(nameof(UnlistedStatement), thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Children_LeafKinds_ReturnNone()
    {
        var leaves = LeafInstances();

        Assert.Equal(s_leafKinds.Order(), leaves.Select(static leaf => leaf.GetType().Name).Order());
        Assert.All(leaves, static leaf => Assert.Empty(IrNodeChildren.Of(leaf)));
    }

    // One node of each kind without children, from built cases where the builder makes one
    private static IrNode[] LeafInstances()
    {
        var method = IrTestCases.BuildCase("InVariable");
        var compilation = IrTestCases.Compile(IrTestCases.BuilderCases);
        var intType = compilation.GetSpecialType(SpecialType.System_Int32);
        var source = method.Body.Source;
        var reference = IrNodeChildren.DescendantsAndSelf(method.Body).OfType<IrVariableReference>().First();
        var jumps = IrTestCases.Build(IrTestCases.JumpCases, "IrJumpCases.Jumps", "BreakInFor");
        var loops = IrTestCases.Build(IrTestCases.LoopCases, "IrLoopCases.Loops", "ForEachString");
        var opaque = IrNodeChildren.DescendantsAndSelf(loops.Body).OfType<IrOpaqueStatement>().First();
        return
        [
            new IrConstant(1, null, intType, source),
            new IrDefaultValue(intType, IrCategory.Value, source),
            new IrDiscard(intType, source),
            new IrInitializedObject(intType, source),
            reference,
            new IrOpaqueExpression(opaque.Syntax, null, IrOpaqueReason.UnsupportedShape, IrOpaqueSplit.None, intType,
                IrCategory.Value, source),
            opaque,
            IrNodeChildren.DescendantsAndSelf(jumps.Body).OfType<IrJump>().First()
        ];
    }

    // The concrete kinds of node of the compiler's IR sources (with extra files) that no arm of the switch of
    // IrNodeChildren.Of names, and the kinds of the arm that returns no children
    private static (string[] WithoutArm, string[] Leaves) ArmsOfOf((string Path, string Source)[] extra)
    {
        var folder = RepositoryPaths.Combine("src", "Compiler", "Kassyi.Curius.Compiler", "Ir");
        var files = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Select(static path => (path, File.ReadAllText(path)))
            .Concat(extra)
            .ToArray();
        var compilation = RoslynTestUtility.CreateCompilationAt(files);
        var node = compilation.GetTypeByMetadataName("Kassyi.Curius.Compiler.Ir.IrNode") ??
                   throw new InvalidOperationException("IrNode not found.");

        var kinds = new List<INamedTypeSymbol>();
        INamedTypeSymbol? children = null;
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration) is not { } type)
                {
                    continue;
                }

                if (type.Name == "IrNodeChildren")
                {
                    children = type;
                }

                if (!type.IsAbstract && DerivesFrom(type, node))
                {
                    kinds.Add(type);
                }
            }
        }

        var of = (children ?? throw new InvalidOperationException("IrNodeChildren not found."))
            .GetMembers("Of")
            .OfType<IMethodSymbol>()
            .Single()
            .DeclaringSyntaxReferences[0]
            .GetSyntax();
        var ofModel = compilation.GetSemanticModel(of.SyntaxTree);
        var named = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var leaves = new List<string>();
        foreach (var arm in of.DescendantNodes().OfType<SwitchExpressionArmSyntax>())
        {
            var armTypes = TypesOf(arm.Pattern, ofModel).ToList();
            named.UnionWith(armTypes);
            if (arm.Expression is CollectionExpressionSyntax { Elements.Count: 0 })
            {
                leaves.AddRange(armTypes.Select(static type => type.Name));
            }
        }

        var withoutArm = kinds
            .Where(kind => !named.Contains(kind))
            .Select(static kind => kind.Name)
            .Order()
            .ToArray();
        return (withoutArm, [.. leaves]);
    }

    // The types a pattern names: X x, X, X { }, and each side of X or Y
    private static IEnumerable<ITypeSymbol> TypesOf(PatternSyntax pattern, SemanticModel model)
    {
        foreach (var part in pattern.DescendantNodesAndSelf().OfType<PatternSyntax>())
        {
            SyntaxNode? type = part switch
            {
                DeclarationPatternSyntax declaration => declaration.Type,
                TypePatternSyntax typePattern => typePattern.Type,
                RecursivePatternSyntax recursive => recursive.Type,
                ConstantPatternSyntax constant => constant.Expression,
                _ => null
            };
            if (type is not null && model.GetSymbolInfo(type).Symbol is ITypeSymbol symbol)
            {
                yield return symbol;
            }
        }
    }

    private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
            {
                return true;
            }
        }

        return false;
    }

    // A kind of statement no row of IrNodeChildren.Of names
    private sealed class UnlistedStatement(IrSource source) : IrStatement(source);
}
