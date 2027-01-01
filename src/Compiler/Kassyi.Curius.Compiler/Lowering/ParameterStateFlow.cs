using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Records where the states of a lowered state machine read, change and replace the parameters that a resume passes
/// again, field by field (<see cref="ParameterParts"/>).
/// </summary>
/// <param name="parameters">The parameters to follow.</param>
/// <param name="kept">The parameters of which the frame keeps parts.</param>
/// <param name="body">The state switch of the lowered state machine.</param>
/// <param name="semanticModel">The semantic model of the tree that declares the kernel or device function.</param>
internal sealed class ParameterStateFlow(
    ImmutableArray<IParameterSymbol> parameters,
    ImmutableArray<KeptParameter> kept,
    SwitchStatementSyntax body,
    SemanticModel semanticModel) : LoweredStateFlow(semanticModel)
{
    private readonly ParameterParts _parts = new(parameters, kept, body, semanticModel);

    // The parts that the call around the visited arguments writes, and whether it leaves the value there
    private ImmutableArray<(ParameterPart Part, bool KeepsValue)>.Builder _outArguments =
        ImmutableArray.CreateBuilder<(ParameterPart Part, bool KeepsValue)>();

    // Of the body that the last use was in: the copies of an inlined iterator have a body of their own
    private (IOperation Root, ReferenceWrites Writes)? _references;

    /// <summary>
    /// The parameters with a part whose change reaches a split and that some path from the next state reads before it
    /// replaces it, without the parts that the frame keeps.
    /// </summary>
    public ImmutableArray<ISymbol>.Builder FindLostChanges()
    {
        Build(body);
        var lostKeys = CreateSolver(_parts.KeyCount).FindChangedLiveAcrossSplit();
        var lost = ImmutableArray.CreateBuilder<ISymbol>();
        for (var i = 0; i < parameters.Length; i++)
        {
            if (_parts[i].IsLostIn(lostKeys))
            {
                lost.Add(parameters[i]);
            }
        }

        return lost;
    }

    public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.SimpleAssignmentExpression) && _parts.FindTarget(node.Left) is { } part &&
            (!part.IsReference || node.Right is RefExpressionSyntax))
        {
            // The new value is evaluated before the part takes it
            Visit(node.Right);
            AddReplacement(part);
        }
        else
        {
            base.VisitAssignmentExpression(node);
        }
    }

    // The call writes its out arguments after all of its arguments were evaluated: Take(out s, s[0]) reads the old s
    public override void VisitArgumentList(ArgumentListSyntax node)
    {
        var outer = _outArguments;
        _outArguments = ImmutableArray.CreateBuilder<(ParameterPart Part, bool KeepsValue)>();
        base.VisitArgumentList(node);
        foreach (var (part, keepsValue) in _outArguments)
        {
            if (keepsValue)
            {
                AddReplacement(part);
            }
            else
            {
                AddChange(part);
            }
        }

        _outArguments = outer;
    }

    public override void VisitArgument(ArgumentSyntax node)
    {
        if (node.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) &&
            _parts.FindTarget(node.Expression) is { IsReference: false } part)
        {
            _outArguments.Add((part, KeepsOutValue(node)));
        }
        else
        {
            base.VisitArgument(node);
        }
    }

    public override void VisitIdentifierName(IdentifierNameSyntax node)
    {
        if (_parts.Find(node, out var expression) is not { } part)
        {
            return;
        }

        if (_parts.TryGetMemberUse(node, out var memberUse))
        {
            foreach (var read in memberUse.Reads)
            {
                AddRead(read);
            }

            foreach (var changed in memberUse.Changes)
            {
                AddChange(changed);
            }

            return;
        }

        if (!part.IsReference && IsDeconstructionTarget(expression))
        {
            AddReplacement(part);
            return;
        }

        AddRead(part);

        // A reference keeps its binding whatever is written through it
        if (!part.IsReference &&
            (SemanticModel.GetSafeOperation(node) is not { } use || MayChange(use)))
        {
            AddChange(part);
        }
    }

    // The use itself, or a write of an element inside the parameter, which the analyzer asks in the same way
    private bool MayChange(IOperation use)
    {
        if (ParameterChanges.MayChange(use))
        {
            return true;
        }

        var root = use;
        while (root.Parent is { } parent)
        {
            root = parent;
        }

        if (_references is not { } references || references.Root != root)
        {
            references = (root, new ReferenceWrites(root, SemanticModel.Compilation));
            _references = references;
        }

        return ParameterPartChanges.FindWrites(references.Writes, use).Length > 0;
    }

    private void AddRead(ParameterPart part)
    {
        for (var key = part.FirstKey; key < part.EndKey; key++)
        {
            Add(LivenessEvent.Read(key));
        }
    }

    private void AddReplacement(ParameterPart part)
    {
        for (var key = part.FirstKey; key < part.EndKey; key++)
        {
            Add(LivenessEvent.Write(key));
        }

        AddChange(part);
    }

    private void AddChange(ParameterPart part)
    {
        for (var key = part.FirstKey; key < part.EndKey; key++)
        {
            Add(LivenessEvent.Change(key));
        }
    }

    // An element of the left side of (s, (n, m)) = <value>
    private static bool IsDeconstructionTarget(ExpressionSyntax node)
    {
        SyntaxNode current = node;
        while (current.Parent is ParenthesizedExpressionSyntax or ArgumentSyntax { Parent: TupleExpressionSyntax }
               or TupleExpressionSyntax)
        {
            current = current.Parent;
        }

        return current is TupleExpressionSyntax && current.Parent is AssignmentExpressionSyntax assignment &&
               assignment.Left == current;
    }
}
