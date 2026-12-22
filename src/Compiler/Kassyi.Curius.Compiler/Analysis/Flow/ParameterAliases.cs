using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The locals of a method that hold a reference to a tracked parameter or to a part of it (<c>ref int z = ref p.A</c>,
/// <c>Span&lt;int&gt; s = p.Cells</c>, <c>foreach (ref int e in p.Cells)</c>), and where a use of one changes the parameter,
/// for <see cref="LivenessRecorder"/>.
/// </summary>
/// <remarks>
/// [WHY] Making such a local changes nothing, so the change is the use of the local that writes. A local that is given
/// more than one variable is not followed: which one a write through it changes is not known, and correct code must not be
/// rejected (CURI0039).
/// </remarks>
/// <param name="model">The semantic model of the method.</param>
/// <param name="method">The syntax of the method.</param>
internal sealed class ParameterAliases(SemanticModel model, SyntaxNode method)
{
    private readonly HashSet<ILocalSymbol> _followed = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<SyntaxNode, HashSet<IParameterSymbol>> _changes = new();
    private readonly Dictionary<ILocalSymbol, LocalUses> _locals = new(SymbolEqualityComparer.Default);
    private bool _built;

    /// <summary>
    /// Whether the local that keeps the reference <paramref name="use"/> names is followed, so that its uses say what
    /// changes the parameter.
    /// </summary>
    public bool Follows(IOperation use)
    {
        Build();
        return VariableUses.GetStore(use) is { } local && _followed.Contains(local);
    }

    /// <summary>The tracked parameters that the use of a local at <paramref name="reference"/> changes.</summary>
    public IEnumerable<IParameterSymbol> ChangedAt(ILocalReferenceOperation reference)
    {
        if (!MayHoldReference(reference.Local))
        {
            return [];
        }

        Build();
        return _changes.TryGetValue(reference.Syntax, out var parameters) ? parameters : [];
    }

    private static bool MayHoldReference(ILocalSymbol local) =>
        local.RefKind == RefKind.Ref || SpanWriteClassifier.IsWritableSpan(local.Type);

    private void Build()
    {
        if (_built)
        {
            return;
        }

        _built = true;
        if (model.GetOperation(method) is not { } root)
        {
            return;
        }

        var parameters = ImmutableArray.CreateBuilder<IParameterReferenceOperation>();
        foreach (var operation in root.Descendants())
        {
            if (operation is IParameterReferenceOperation parameter &&
                LivenessRecorder.IsTrackedParameter(parameter.Parameter))
            {
                parameters.Add(parameter);
            }

            CollectLocal(operation);
        }

        foreach (var reference in parameters)
        {
            // Making the local changes nothing. What is not known of its uses counts as it does for the parameter itself
            if (ParameterChanges.Follow(reference, out var use) == VariableUse.Stored)
            {
                FollowStore(use, reference.Parameter, ParameterChanges.IsParameterOrField(use),
                    new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default));
            }
        }
    }

    // The uses of each local, and how often it is given a variable to refer to
    private void CollectLocal(IOperation operation)
    {
        switch (operation)
        {
            case IVariableDeclaratorOperation { Symbol: var declared } declarator when MayHoldReference(declared):
                // The variable of a foreach has no initializer; a declarator without one gives the local nothing
                if (declarator.Initializer is not null || declarator.Parent is IForEachLoopOperation)
                {
                    UsesOf(declared).Stores++;
                }

                break;
            case ILocalReferenceOperation { Local: var local } reference when MayHoldReference(local):
                var uses = UsesOf(local);
                uses.References.Add(reference);
                if (IsGivenAnotherVariable(reference))
                {
                    uses.Stores++;
                }

                break;
        }
    }

    private static bool IsGivenAnotherVariable(ILocalReferenceOperation reference) => reference.Parent switch
    {
        ISimpleAssignmentOperation assignment when assignment.Target == reference =>
            assignment.IsRef || reference.Local.RefKind == RefKind.None,
        IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } => reference.Local.RefKind == RefKind.None,
        ITupleOperation tuple => reference.Local.RefKind == RefKind.None && ParameterChanges.IsDeconstructionTarget(tuple),
        _ => false
    };

    private LocalUses UsesOf(ILocalSymbol local)
    {
        if (!_locals.TryGetValue(local, out var uses))
        {
            uses = new LocalUses();
            _locals.Add(local, uses);
        }

        return uses;
    }

    // Returns whether the uses of the local that keeps the reference are followed. A local has one store, so
    // locals never form a cycle; each is visited once, because the branches of a ref conditional can name the same one
    private bool FollowStore(IOperation use, IParameterSymbol parameter, bool takenChanges, HashSet<ILocalSymbol> visited)
    {
        if (VariableUses.GetStore(use) is not { } local || !_locals.TryGetValue(local, out var uses) || uses.Stores != 1)
        {
            return false;
        }

        _followed.Add(local);
        if (!visited.Add(local))
        {
            return true;
        }

        foreach (var reference in uses.References)
        {
            var changes = ParameterChanges.Follow(reference, out var last) switch
            {
                VariableUse.Changed => true,
                VariableUse.Read => false,
                VariableUse.Stored => !FollowStore(last, parameter, takenChanges, visited) && takenChanges,
                _ => takenChanges
            };
            if (changes)
            {
                AddChange(reference.Syntax, parameter);
            }
        }

        return true;
    }

    private void AddChange(SyntaxNode use, IParameterSymbol parameter)
    {
        if (!_changes.TryGetValue(use, out var parameters))
        {
            parameters = new HashSet<IParameterSymbol>(SymbolEqualityComparer.Default);
            _changes.Add(use, parameters);
        }

        parameters.Add(parameter);
    }

    // The references to one local, and how many variables it is given
    private sealed class LocalUses
    {
        public ImmutableArray<ILocalReferenceOperation>.Builder References { get; } =
            ImmutableArray.CreateBuilder<ILocalReferenceOperation>();

        public int Stores { get; set; }
    }
}
