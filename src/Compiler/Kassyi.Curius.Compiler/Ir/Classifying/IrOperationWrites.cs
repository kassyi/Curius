using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Ir.Classifying;

/// <summary>
/// What evaluating an IR expression writes by the operations of the source it was built from, for
/// <see cref="IrEffects"/>: <see cref="DeviceFunctionOperationWrites.ClassifyExpression"/>, which
/// <see cref="ExpressionEffects"/> asks of the syntax, so that both routes see the same calls.
/// </summary>
/// <remarks>
/// A node finds its source by <see cref="IrNode.Source"/>. A part that a pass evaluated into a temporary before does
/// not run where the temporary stands: the temporary keeps the span of the part, which is left out. A node that stands
/// for no syntax is not asked itself, only its children, since its span is that of something else.
/// </remarks>
internal static class IrOperationWrites
{
    /// <summary>
    /// Adds what evaluating <paramref name="expression"/> writes to <paramref name="walker"/>. With
    /// <paramref name="isStored"/> the expression is the target of a simple assignment, whose setter runs with the store.
    /// </summary>
    public static void AddTo(IrEffectWalker walker, IrExpression expression, bool isStored = false)
    {
        if (walker.ReadsAndWritesMemory)
        {
            return;
        }

        var effect = Classify(expression, walker.Compilation, isStored);
        if (effect.AddsMemoryRead())
        {
            walker.ReadMemory();
        }

        walker.AddMemoryEffect(effect);
    }

    private static DeviceFunctionEffect Classify(IrNode node, Compilation compilation, bool isStored)
    {
        // The value of the temporary was evaluated before, and nothing is applied to it
        if (IsTemporary(node))
        {
            return DeviceFunctionEffect.None;
        }

        var tree = SemanticModelExtensions.GetSyntaxTrees(compilation)[node.Source.TreeOrdinal];
        var found = FindExpression(tree, node.Source.Span);
        // [WHY] The builder folds the conversion of a null or default literal into the constant, a node that C# inserted
        if (node is not IrExpression expression ||
            !(StandsForSyntax(expression) || (node is IrConstant && found is LiteralExpressionSyntax)))
        {
            return ClassifyChildren(node, compilation);
        }

        return found is { } syntax
            ? DeviceFunctionOperationWrites.ClassifyExpression(
                syntax, compilation.GetCachedSemanticModel(tree), isStored, FindMoved(expression, compilation))
            : DeviceFunctionEffect.Memory;
    }

    private static DeviceFunctionEffect ClassifyChildren(IrNode node, Compilation compilation)
    {
        var effect = DeviceFunctionEffect.None;
        foreach (var child in IrNodeChildren.Of(node))
        {
            effect |= Classify(child, compilation, isStored: false);
        }

        return effect;
    }

    // A conversion that C# inserted has the span of its operand and is applied to it; any other node that C# or a pass
    // made (a default argument, the implicit this) has the span of what it was made for
    private static bool StandsForSyntax(IrExpression expression)
    {
        while (expression is IrConversion { Source.Synthesized: true } inserted)
        {
            expression = inserted.Operand;
        }

        return !expression.Source.Synthesized || IsTemporary(expression);
    }

    private static bool IsTemporary(IrNode node) =>
        node is IrVariableReference { Variable.Kind: IrVariableKind.Temporary };

    // The parts of the source whose place a temporary took
    private static List<SyntaxNode>? FindMoved(IrExpression expression, Compilation compilation)
    {
        List<SyntaxNode>? moved = null;
        foreach (var node in IrNodeChildren.DescendantsAndSelf(expression))
        {
            if (!IsTemporary(node))
            {
                continue;
            }

            var tree = SemanticModelExtensions.GetSyntaxTrees(compilation)[node.Source.TreeOrdinal];
            for (SyntaxNode? part = tree.GetRoot().FindNode(node.Source.Span, getInnermostNodeForTie: true);
                 part is ExpressionSyntax && part.Span == node.Source.Span;
                 part = part.Parent)
            {
                moved ??= [];
                moved.Add(part);
            }
        }

        return moved;
    }

    // The outermost expression at span; the variable that an out argument declares has the span of its name alone
    private static ExpressionSyntax? FindExpression(SyntaxTree tree, TextSpan span)
    {
        var node = tree.GetRoot().FindNode(span, getInnermostNodeForTie: true);
        if (node is SingleVariableDesignationSyntax { Parent: DeclarationExpressionSyntax declaration })
        {
            return declaration;
        }

        if (node.Span != span || node is not ExpressionSyntax expression)
        {
            return null;
        }

        while (expression.Parent is ExpressionSyntax parent && parent.Span == span)
        {
            expression = parent;
        }

        return expression;
    }
}
