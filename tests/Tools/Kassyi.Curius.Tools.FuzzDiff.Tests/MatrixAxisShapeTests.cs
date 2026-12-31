#nullable enable

using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tools.FuzzDiff.Tests;

/// <summary>Tests that a value of an axis of <c>fuzz-diff matrix</c> gives the C# that its name promises. A value that
/// renders something plainer would count as compared although no kernel holds it.</summary>
public sealed class MatrixAxisShapeTests
{
    // The statements around the form, from the inside, and the using declarations beside them
    private const string ExpectedSurrounds =
        """
        none:
        for: ForStatement
        foreach: ForEachStatement over an array of laps
        using: UsingStatement
        switch: SwitchStatement
        using-declaration: using declaration
        foreach-source: ForEachStatement over the place
        """;

    // The node that declares v and the three around it
    private const string ExpectedDeclarations =
        """
        plain: VariableDeclarator VariableDeclaration LocalDeclarationStatement Block
        out-var: SingleVariableDesignation DeclarationExpression Argument ArgumentList
        deconstruction-var: SingleVariableDesignation ParenthesizedVariableDesignation DeclarationExpression SimpleAssignmentExpression
        deconstruction-typed: SingleVariableDesignation DeclarationExpression Argument TupleExpression
        """;

    // The variable that holds x, and what the later operand assigns to; an element has no symbol of its own
    private const string ExpectedPlaces =
        """
        local: Local None int, written as Local
        field: Local None HoldInt, written as Field
        nested-field: Local None OuterInt, written as Field
        array: Local None int[], written as element
        pointer: Local None int*, written as element
        span: Local None Span<int>, written as Property
        inline-array: Local None InlineInt, written as element
        fixed-buffer: Local None FixedInt, written as element
        tuple-field: Local None (int A, int B), written as Field
        ref-local: Local Ref int, written as Local
        foreach-variable-field: foreach Local None HoldCountInt, not written
        held-inline-array: Local None HoldInlineInt*, written as element
        primary-parameter: Parameter int, written as Parameter
        this-field: Field int, written as Field
        ref-property: Local None RefHoldInt, written as Property
        init-readonly-field: Field readonly int, written as Field
        """;

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void RenderKernel_EverySurround_StandsInTheStatementOfItsName() =>
        // mutant: surround=switch renders the statement alone
        AssertTable(ExpectedSurrounds, MatrixAxisId.Surround, "place=array", static (kernel, method, _) =>
        {
            var cell = new MatrixCell(kernel);
            string form = cell.RenderForm();
            string storage = cell.Place.Storage(cell.Names);
            var block = method.DescendantNodes().OfType<BlockSyntax>().Last(b => IsForm(b, form));
            var around = block.Ancestors().TakeWhile(a => a != method)
                .Where(static a => a is StatementSyntax and not BlockSyntax)
                .Select(a => a is ForEachStatementSyntax { Expression: IdentifierNameSyntax source }
                    ? $"{a.Kind()} over {(source.Identifier.ValueText == storage ? "the place" : "an array of laps")}"
                    : a.Kind().ToString());
            var declarations = method.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
                .Where(static d => d.UsingKeyword.IsKind(SyntaxKind.UsingKeyword))
                .Select(static _ => "using declaration");
            return string.Join(' ', around.Concat(declarations));
        });

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void RenderKernel_EveryDeclaration_DeclaresTheValueInTheWayOfItsName() =>
        // mutant: decl=out-var renders an ordinary declaration
        AssertTable(ExpectedDeclarations, MatrixAxisId.Declaration, "place=local", static (kernel, method, model) =>
        {
            var node = method.DescendantNodes().Single(n => model.GetDeclaredSymbol(n) is ILocalSymbol local &&
                local.Name == new MatrixCell(kernel).Names.Local("v"));
            return string.Join(' ', node.AncestorsAndSelf().Take(4).Select(static n => n.Kind()));
        });

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void RenderKernel_EveryPlace_HoldsTheValueInTheVariableOfItsName() =>
        // mutant: place=ref-local declares a copy, or place=ref-property is written as the field behind it
        AssertTable(ExpectedPlaces, MatrixAxisId.Place, "form=binary", static (kernel, method, model) =>
        {
            var cell = new MatrixCell(kernel);
            // The twin has a local of the same name; a statement in a member of a struct stands outside both
            var scope = cell.Place.Owner == MatrixPlaceOwner.None ? method : method.SyntaxTree.GetRoot();
            var root = scope.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(d => d.Identifier.ValueText == cell.Names.Local("e") + "N0");
            var name = root.DescendantNodes().OfType<IdentifierNameSyntax>().First();
            string variable = model.GetSymbolInfo(name).Symbol switch
            {
                ILocalSymbol local => $"{Loop(local)}Local {local.RefKind} {NameOf(local.Type)}",
                IFieldSymbol field => $"Field {(field.IsReadOnly ? "readonly " : "")}{NameOf(field.Type)}",
                IParameterSymbol parameter => $"Parameter {NameOf(parameter.Type)}",
                var symbol => $"{symbol?.Kind}",
            };
            if (cell.Value(MatrixAxisId.Later) != MatrixAxes.Assign)
            {
                return variable + ", not written";
            }

            var member = root.Ancestors().First(static a => a is MethodDeclarationSyntax or AccessorDeclarationSyntax);
            var target = member.DescendantNodes().OfType<AssignmentExpressionSyntax>().Single(static a =>
                a.Right is CastExpressionSyntax { Expression: LiteralExpressionSyntax { Token.ValueText: "77" } }).Left;
            return $"{variable}, written as {model.GetSymbolInfo(target).Symbol?.Kind.ToString() ?? "element"}";

            static string Loop(ILocalSymbol local) =>
                local.DeclaringSyntaxReferences.Single().GetSyntax() is ForEachStatementSyntax ? "foreach " : "";
#pragma warning disable RS0030 // The table of the places shows the type names to people, as C# writes them
            static string NameOf(ITypeSymbol t) => t.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
#pragma warning restore RS0030
        });

    [Theory]
    [InlineData(true, "no", 1)]
    [InlineData(true, "yes", 1)]
    [InlineData(false, "no", 0)]
    [InlineData(false, "yes", 1)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void RenderKernel_Mask_IsReadByEveryStackKernel(bool isStack, string mask, int reads)
    {
        var kernel = new MatrixKernel(0, MatrixTests.Cell($"mask={mask}"), isStack);
        var method = Method(MatrixCellEmitter.RenderKernel(kernel));

        // mutant: a Stack kernel reads the mask only with mask=yes, so that the way it suspends then is not compared
        Assert.Equal(reads, method.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(static call =>
            call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ActiveMask" }));
    }

    private static MethodDeclarationSyntax Method(string kernel)
    {
        var method = FuzzSyntaxHelpers.ParseFirstMethod($"class C {{ {kernel} }}");
        Assert.NotNull(method);
        return method;
    }

    private static bool IsForm(BlockSyntax block, string form) =>
        block.IsEquivalentTo(SyntaxFactory.ParseStatement($"{{ {form} }}"), topLevel: false);

    // One line per value of the axis: its name and what the kernel holds
    private static void AssertTable(
        string expected,
        MatrixAxisId axis,
        string others,
        Func<MatrixKernel, MethodDeclarationSyntax, SemanticModel, string> describe)
    {
        var values = MatrixAxes.All[(int)axis].Values;
        var kernels = values.Select((_, i) =>
        {
            // C# does not let every later operand write to every place, so take the first one that fits
            int[] cell = MatrixTests.Cell(others);
            cell[(int)axis] = i;
            int later = (int)MatrixAxisId.Later;
            while (MatrixConstraints.Find(cell) is not null)
            {
                Assert.True(++cell[later] < MatrixAxes.All[later].Values.Count, values[i]);
            }

            return new MatrixKernel(i, cell, IsStack: false);
        }).ToArray();
        var compilation = FuzzTestCompilationHelper.CreateCompilation(
            MatrixCellEmitter.BuildBatch(kernels).KernelsSource, "MatrixAxisShapes", OptimizationLevel.Debug, out _);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var lines = kernels.Select((kernel, i) =>
        {
            var method = compilation.SyntaxTrees.SelectMany(static t => t.GetRoot().DescendantNodes())
                .OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == kernel.Name);
            string text = describe(kernel, method, compilation.GetSemanticModel(method.SyntaxTree));
            return text.Length == 0 ? $"{values[i]}:" : $"{values[i]}: {text}";
        });
        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', lines));
    }
}
