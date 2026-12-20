using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Compiler.Ir;

/// <summary>
/// The invariants of labels, jumps and iteration variables, for <see cref="IrInvariants"/>: I32 a jump's target is in
/// scope, I33 each label is owned once, I34 the variable of a foreach is declared by the loop alone.
/// </summary>
internal sealed class IrJumpInvariants
{
    private readonly Action<IrSource, string> _report;
    private readonly Dictionary<IrLabel, IrStatement> _owners = [];
    private readonly Dictionary<IrLabeledStatement, IrBlock> _blocksOfLabels = [];
    private readonly HashSet<IrVariable> _declared = [];
    private readonly List<IrForEach> _forEachLoops = [];

    private IrJumpInvariants(Action<IrSource, string> report) => _report = report;

    /// <summary>Reports the violations of I32 to I34 in <paramref name="body"/>.</summary>
    /// <param name="body">The body of a method.</param>
    /// <param name="report">Called with the position and the text of each violation.</param>
    public static void Check(IrBlock body, Action<IrSource, string> report)
    {
        var checker = new IrJumpInvariants(report);

        // [WHY] A goto may jump forward, so the owner of every label is found before any jump is checked
        checker.CollectOwners(body, null);
        checker.CheckJumps(body, ImmutableStack<IrNode>.Empty);
        checker.CheckForEachVariables();
    }

    // I33, and for I32 the nearest block of each labeled statement, through a chain of labels
    private void CollectOwners(IrNode node, IrBlock? block)
    {
        switch (node)
        {
            case IrLoop loop:
                Own(loop.ContinueLabel, IrLabelKind.Continue, loop);
                Own(loop.ExitLabel, IrLabelKind.Exit, loop);
                break;
            case IrLabeledStatement labeled:
                Own(labeled.Label, IrLabelKind.User, labeled);
                if (block is not null)
                {
                    _blocksOfLabels[labeled] = block;
                }

                break;
        }

        Declare(node);
        var inner = node switch
        {
            IrBlock own => own,
            IrLabeledStatement => block,
            _ => null
        };
        foreach (var child in IrNodeChildren.Of(node))
        {
            CollectOwners(child, inner);
        }
    }

    private void Own(IrLabel label, IrLabelKind kind, IrStatement owner)
    {
        if (label.Kind != kind)
        {
            _report(owner.Source, $"I33: a label of kind {label.Kind} is owned as {kind}");
        }

        if (_owners.ContainsKey(label))
        {
            _report(owner.Source, $"I33: the label {label.Name} has more than one owner");
            return;
        }

        _owners.Add(label, owner);
    }

    // I32 with the ancestors of <node>, the innermost on top
    private void CheckJumps(IrNode node, ImmutableStack<IrNode> ancestors)
    {
        if (node is IrJump jump)
        {
            CheckJump(jump, ancestors);
        }

        var inner = ancestors.Push(node);
        foreach (var child in IrNodeChildren.Of(node))
        {
            CheckJumps(child, inner);
        }
    }

    private void CheckJump(IrJump jump, ImmutableStack<IrNode> ancestors)
    {
        if (!_owners.TryGetValue(jump.Target, out var owner))
        {
            _report(jump.Source, $"I32: the target {jump.Target.Name} of a jump has no owner in the method");
            return;
        }

        var inScope = jump.Kind == IrJumpKind.GoTo
            ? owner is IrLabeledStatement labeled && _blocksOfLabels.TryGetValue(labeled, out var block) &&
              Holds(ancestors, block)
            : NearestLoop(ancestors) == owner;
        if (!inScope)
        {
            _report(jump.Source, jump.Kind == IrJumpKind.GoTo
                ? $"I32: the label {jump.Target.Name} is not in a block that holds the goto"
                : "I32: a break or continue does not go to a label of the nearest enclosing loop");
        }
    }

    private static bool Holds(ImmutableStack<IrNode> ancestors, IrNode node)
    {
        foreach (var ancestor in ancestors)
        {
            if (ancestor == node)
            {
                return true;
            }
        }

        return false;
    }

    private static IrLoop? NearestLoop(ImmutableStack<IrNode> ancestors)
    {
        foreach (var ancestor in ancestors)
        {
            if (ancestor is IrLoop loop)
            {
                return loop;
            }
        }

        return null;
    }

    // The variables a node declares other than the iteration variable of a foreach
    private void Declare(IrNode node)
    {
        var declared = node switch
        {
            IrBlock block => block.Locals,
            IrSequence sequence => sequence.Locals,
            IrWhile @while => @while.Locals,
            IrDoWhile doWhile => doWhile.ConditionLocals,
            IrFor @for => @for.Locals.AddRange(@for.ConditionLocals),
            IrLocalDeclaration declaration => [declaration.Variable],
            _ => ImmutableArray<IrVariable>.Empty
        };
        foreach (var variable in declared)
        {
            _declared.Add(variable);
        }

        if (node is IrForEach forEach)
        {
            _forEachLoops.Add(forEach);
        }
    }

    // I34
    private void CheckForEachVariables()
    {
        var seen = new HashSet<IrVariable>();
        foreach (var loop in _forEachLoops)
        {
            if (_declared.Contains(loop.Variable) || !seen.Add(loop.Variable))
            {
                _report(loop.Source, $"I34: the iteration variable {loop.Variable.Name} is declared outside its loop");
            }
        }
    }
}
