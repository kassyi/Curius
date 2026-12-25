namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>A temporary that a lowering pass declared, by name (<see cref="LoweringAnnotations.TemporaryAnnotationKind"/>).</summary>
/// <param name="Name">The name of the temporary.</param>
internal sealed record LoweringTemporary(string Name);

/// <summary>
/// A set of variables that an expression reads or writes: locals and by-value parameters by symbol, a temporary of the
/// lowering (<see cref="LoweringTemporary"/>), or a name that the semantic model does not know; and two coarse members:
/// <see cref="Memory"/> (array elements, pointers, shared memory, <c>ref</c> parameters, static fields) and
/// <see cref="AllLocals"/> (a call that may touch any local: a local function or a delegate).
/// </summary>
internal struct VariableSet
{
    private ImmutableArray<object>.Builder? _variables;

    /// <summary>Memory that is not a local: two sets with <see cref="Memory"/> overlap.</summary>
    public bool Memory;

    /// <summary>
    /// Every local: overlaps any set that names a local, or a name that may be one. A
    /// <see cref="LoweringTemporary"/> is none: no code of the user can name it.
    /// </summary>
    public bool AllLocals;

    public readonly bool IsEmpty => !Memory && !AllLocals && _variables is not { Count: > 0 };

    private readonly bool HasLocals =>
        AllLocals ||
        (_variables != null &&
         _variables
             .AsStackEnumerable()
             .Any(static variable => variable is not LoweringTemporary));

    /// <summary>
    /// Adds a local or by-value parameter (<see cref="ISymbol"/>), a <see cref="LoweringTemporary"/> or the name of an
    /// unresolved identifier.
    /// </summary>
    public void Add(object variable)
    {
        _variables ??= ImmutableArray.CreateBuilder<object>();
        if (!_variables
                .AsStackEnumerable()
                .Any(variable, static (existing, v) => existing is LoweringTemporary == v is LoweringTemporary &&
                                                       IsSame(existing, v)))
        {
            _variables.Add(variable);
        }
    }

    /// <summary>Adds the variables of the location <paramref name="root"/>; memory if it is memory.</summary>
    public void AddRoot(in EffectRoot root)
    {
        foreach (var variable in root.Variables)
        {
            Add(variable);
        }

        Memory |= root.IsMemory;
    }

    /// <summary>Adds <see cref="Memory"/> and <see cref="AllLocals"/>: what an unknown expression may touch.</summary>
    public void AddUnknown() => Memory = AllLocals = true;

    /// <summary>The variables of this set and of <paramref name="other"/>, in a set of its own.</summary>
    public readonly VariableSet Union(in VariableSet other)
    {
        var union = new VariableSet { Memory = Memory || other.Memory, AllLocals = AllLocals || other.AllLocals };
        union.AddAll(_variables);
        union.AddAll(other._variables);
        return union;
    }

    private void AddAll(ImmutableArray<object>.Builder? variables)
    {
        if (variables == null)
        {
            return;
        }

        foreach (var variable in variables)
        {
            Add(variable);
        }
    }

    /// <summary>Whether a variable of this set may be the same as a variable of <paramref name="other"/>.</summary>
    public readonly bool Overlaps(in VariableSet other)
    {
        if ((Memory && other.Memory) || (AllLocals && other.HasLocals) || (other.AllLocals && HasLocals))
        {
            return true;
        }

        return _variables != null &&
               _variables
                   .AsStackEnumerable()
                   .Any(other, static (variable, set) => set.Contains(variable));
    }

    /// <summary>
    /// Whether both sets name the binding of one ref variable (<see cref="RefBindings"/>), whatever else they hold.
    /// </summary>
    public readonly bool OverlapsBinding(in VariableSet other) =>
        _variables != null &&
        _variables
            .AsStackEnumerable()
            .Any(other, static (variable, set) => RefBindings.IsRefVariable(variable) && set.Contains(variable));

    /// <summary>Whether every variable of this set is a variable of <paramref name="other"/>.</summary>
    public readonly bool IsSubsetOf(in VariableSet other)
    {
        if ((Memory && !other.Memory) || (AllLocals && !other.AllLocals))
        {
            return false;
        }

        return _variables == null ||
               _variables
                   .AsStackEnumerable()
                   .All(other, static (variable, set) =>
                       (set.AllLocals && variable is not LoweringTemporary) || set.Contains(variable));
    }

    /// <summary>The members of the set, for test messages: <c>{memory, all-locals, x, y}</c>.</summary>
    public override readonly string ToString()
    {
        var writer = new SourceWriter();
        writer.Append("{");
        var separator = "";
        if (Memory)
        {
            writer.Append("memory");
            separator = ", ";
        }

        if (AllLocals)
        {
            writer.Append($"{separator}all-locals");
            separator = ", ";
        }

        foreach (var variable in _variables ?? (IEnumerable<object>)[])
        {
            writer.Append($"{separator}{(variable as ISymbol)?.Name ?? NameOf(variable)}");
            separator = ", ";
        }

        writer.Append("}");
        return writer.ToString();
    }

    /// <summary>
    /// Whether the set names <paramref name="variable"/> (a symbol, a temporary or a name). A temporary and a name
    /// without a symbol are the same variable when they are spelled the same: a use of a temporary may lack its mark.
    /// </summary>
    public readonly bool Contains(object variable) =>
        _variables != null &&
        _variables
            .AsStackEnumerable()
            .Any(variable, static (existing, v) => IsSame(existing, v));

    private static bool IsSame(object left, object right) =>
        left is ISymbol symbol
            ? right is ISymbol other && symbol.IsEqualTo(other)
            : right is not ISymbol && NameOf(left) == NameOf(right);

    private static string? NameOf(object variable) =>
        variable is LoweringTemporary temporary ? temporary.Name : variable.ToString();
}
