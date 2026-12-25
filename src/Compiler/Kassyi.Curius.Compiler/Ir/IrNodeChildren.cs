using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Compiler.Ir;

/// <summary>The nodes directly below a node, and the role a child has for its parent.</summary>
internal static class IrNodeChildren
{
    /// <summary>
    /// The nodes directly below <paramref name="node"/>, in spelling order: the order a writer spells them, a receiver
    /// before the arguments, the arguments in parameter order; an opaque node, a leaf and a jump have none. For an
    /// <see cref="IrLoop"/> this is not the order of evaluation: use <see cref="LoopRoleOf"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The kind of <paramref name="node"/> has no row.</exception>
    public static IrNode[] Of(IrNode node) => node switch
    {
        IrBlock block => [.. block.Statements],
        IrLocalDeclaration declaration => Optional(declaration.Initializer),
        IrExpressionStatement statement => [statement.Expression],
        IrReturn @return => Optional(@return.Value),
        IrIf @if => @if.Else is { } @else ? [@if.Condition, @if.Then, @else] : [@if.Condition, @if.Then],
        IrWhile @while => [@while.Condition, @while.Body],
        IrDoWhile doWhile => [doWhile.Body, doWhile.Condition],
        IrFor @for => OfFor(@for),
        IrForEach forEach => [forEach.Collection, forEach.Body],
        IrLabeledStatement labeled => Optional(labeled.Statement),
        IrFieldReference field => Optional(field.Receiver),
        IrElementReference element => [element.Receiver, element.Index],
        IrPropertyReference property => WithArguments(property.Receiver, property.Arguments),
        IrCall call => WithArguments(call.Receiver, call.Arguments),
        IrUnary unary => [unary.Operand],
        IrBinary binary => [binary.Left, binary.Right],
        IrLogical logical => [logical.Left, logical.Right],
        IrConditional conditional => [conditional.Condition, conditional.WhenTrue, conditional.WhenFalse],
        IrNullTest test => [test.Operand],
        IrCoalesce coalesce => [coalesce.Value, coalesce.WhenNull],
        IrConversion conversion => [conversion.Operand],
        IrAssignment assignment => [assignment.Target, assignment.Value],
        IrCompoundAssignment compound => [compound.Target, compound.Value],
        IrIncrement increment => [increment.Target],
        IrAddressOf address => [address.Operand],
        IrStructCreation creation => [.. WithArguments(null, creation.Arguments), .. creation.Initializers],
        IrWith with => [with.Operand, .. with.Initializers],
        IrArrayCreation array => [array.Length, .. array.Elements],
        IrSequence sequence => [.. sequence.SideEffects, sequence.Value],
        IrRuntimeCall runtime => WithRuntimeArguments(runtime.Arguments),
        IrConstant or IrDefaultValue or IrDiscard or IrInitializedObject or IrVariableReference or IrOpaqueExpression
            or IrOpaqueStatement or IrJump => [],
        _ => throw new InvalidOperationException(
            $"IrNodeChildren has no row for a node of kind {node.GetType().Name}.")
    };

    /// <summary>
    /// When <paramref name="child"/>, a node directly below <paramref name="loop"/>, is evaluated in the C# order of
    /// evaluation.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="child"/> is not directly below the loop.</exception>
    public static IrLoopRole LoopRoleOf(IrLoop loop, IrNode child)
    {
        if (child == loop.Body)
        {
            return IrLoopRole.Body;
        }

        IrLoopRole? role = loop switch
        {
            IrWhile @while when child == @while.Condition => IrLoopRole.EachIterationBeforeBody,
            IrDoWhile doWhile when child == doWhile.Condition => IrLoopRole.EachIterationAfterBody,
            IrFor @for when child == @for.Condition => IrLoopRole.EachIterationBeforeBody,
            IrFor @for when child is IrStatement initializer && @for.Before.Contains(initializer) =>
                IrLoopRole.Once,
            IrFor @for when child is IrExpression incrementor && @for.Incrementors.Contains(incrementor) =>
                IrLoopRole.EachIterationAfterBody,
            IrForEach forEach when child == forEach.Collection => IrLoopRole.Once,
            _ => null
        };
        return role ?? throw new InvalidOperationException(
            $"A node of kind {child.GetType().Name} is not a child of the {loop.GetType().Name}.");
    }

    // Spelled as for (before; condition; incrementors) body
    private static IrNode[] OfFor(IrFor @for)
    {
        var children = new List<IrNode>(@for.Before.Length + @for.Incrementors.Length + 2);
        children.AddRange(@for.Before);
        if (@for.Condition is { } condition)
        {
            children.Add(condition);
        }

        children.AddRange(@for.Incrementors);
        children.Add(@for.Body);
        return [.. children];
    }

    /// <summary>Whether <paramref name="predicate"/> holds for <paramref name="node"/> or a node below it; stops at
    /// the first match.</summary>
    public static bool Exists(IrNode node, Func<IrNode, bool> predicate) =>
        predicate(node) ||
        Of(node)
            .AsStackEnumerable()
            .Any(predicate, static (child, match) => Exists(child, match));

    /// <summary><paramref name="node"/> and every node below it, depth first.</summary>
    public static ImmutableArray<IrNode> DescendantsAndSelf(IrNode node)
    {
        var nodes = ImmutableArray.CreateBuilder<IrNode>();
        AddDescendantsAndSelf(node, nodes);
        return nodes.ToImmutable();
    }

    private static void AddDescendantsAndSelf(IrNode node, ImmutableArray<IrNode>.Builder nodes)
    {
        nodes.Add(node);
        foreach (var child in Of(node))
        {
            AddDescendantsAndSelf(child, nodes);
        }
    }

    /// <summary>Whether <paramref name="child"/> is the location that <paramref name="parent"/> writes.</summary>
    public static bool IsWriteTarget(IrNode? parent, IrNode child) => parent switch
    {
        IrAssignment assignment => assignment.Target == child,
        IrCompoundAssignment compound => compound.Target == child,
        IrIncrement increment => increment.Target == child,
        _ => false
    };

    /// <summary>Whether <paramref name="child"/> is the value of an <see langword="out"/> argument of the
    /// parent.</summary>
    public static bool IsOutArgument(IrNode? parent, IrNode child) => parent switch
    {
        IrCall call => IsOutArgument(call.Arguments, child),
        IrPropertyReference property => IsOutArgument(property.Arguments, child),
        IrStructCreation creation => IsOutArgument(creation.Arguments, child),
        IrRuntimeCall runtime => IsOutArgument(runtime.Arguments, child),
        _ => false
    };

    private static bool IsOutArgument(ImmutableArray<IrArgument> arguments, IrNode child) =>
        arguments
            .AsStackEnumerable()
            .Any(child, static (argument, value) =>
                argument.Value == value && argument.Parameter.RefKind == RefKind.Out);

    private static bool IsOutArgument(ImmutableArray<IrRuntimeArgument> arguments, IrNode child) =>
        arguments
            .AsStackEnumerable()
            .Any(child, static (argument, value) =>
                argument.Value == value && argument.RefKind == RefKind.Out);

    private static IrNode[] Optional(IrNode? node) => node is null ? [] : [node];

    private static IrNode[] WithRuntimeArguments(ImmutableArray<IrRuntimeArgument> arguments)
    {
        var children = new IrNode[arguments.Length];
        for (var index = 0; index < arguments.Length; index++)
        {
            children[index] = arguments[index].Value;
        }

        return children;
    }

    private static IrNode[] WithArguments(IrExpression? receiver, ImmutableArray<IrArgument> arguments)
    {
        var offset = receiver is null ? 0 : 1;
        var children = new IrNode[arguments.Length + offset];
        if (receiver is not null)
        {
            children[0] = receiver;
        }

        for (var index = 0; index < arguments.Length; index++)
        {
            children[index + offset] = arguments[index].Value;
        }

        return children;
    }
}
