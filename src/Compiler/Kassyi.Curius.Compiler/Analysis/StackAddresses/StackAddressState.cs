namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// What <see cref="StackAddressFlow"/> knows so far about one method: the addresses that each variable, each local
/// function and the delegates of the method may hold or return, and those stored in memory that no variable names. It
/// only grows.
/// </summary>
internal sealed class StackAddressState
{
    private readonly Dictionary<ISymbol, HeldAddress> _held = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ISymbol, HeldAddress> _targets = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol> _otherNames = new(SymbolEqualityComparer.Default);

    /// <summary>A number that grows whenever something is added: an answer read from this state holds as long as it stays.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// The addresses stored through a pointer, a reference or an element: any load of memory may give them.
    /// </summary>
    public HeldAddress Memory { get; private set; }

    /// <summary>The addresses that a delegate made in the method may return.</summary>
    public HeldAddress DelegateResult { get; private set; }

    /// <summary>The addresses that a call passes to a delegate, whichever delegate it is.</summary>
    public HeldAddress DelegateInput { get; private set; }

    /// <summary>Notes that <paramref name="variable"/> has another name: a write through a pointer may change it.</summary>
    public void AddOtherName(ISymbol variable)
    {
        if (_otherNames.Add(variable))
        {
            Version++;
        }
    }

    /// <summary>
    /// What <paramref name="variable"/> may hold: what was assigned to it, and, when it has another name, what was
    /// stored in memory.
    /// </summary>
    public HeldAddress Of(ISymbol variable)
    {
        _held.TryGetValue(variable, out var held);
        return HasOtherName(variable)
            ? held | (Memory & RoomOf(variable))
            : held;
    }

    /// <summary>
    /// Adds <paramref name="held"/> to a variable, as far as its type has room for it. A write to a variable
    /// that has another name is a write to memory as well.
    /// </summary>
    public void Add(ISymbol variable, HeldAddress held)
    {
        if (HasOtherName(variable))
        {
            AddMemory(held & RoomOf(variable));
        }

        AddTo(_held, variable, held & RoomOf(variable));
    }

    /// <summary>The address that the <c>ref</c> variable <paramref name="reference"/> refers to.</summary>
    public HeldAddress TargetOf(ISymbol reference) =>
        _targets.TryGetValue(reference, out var held) ? held : HeldAddress.None;

    /// <summary>Adds an address that the <c>ref</c> variable <paramref name="reference"/> refers to.</summary>
    public void AddTarget(ISymbol reference, HeldAddress held) =>
        AddTo(_targets, reference, held & HeldAddress.Block);

    /// <summary>Adds what the local function <paramref name="function"/> returns.</summary>
    public void AddResult(IMethodSymbol function, HeldAddress held) =>
        AddTo(_held, function, held & HeldAddress.Block);

    /// <summary>Adds what a delegate of the method returns.</summary>
    public void AddDelegateResult(HeldAddress held)
    {
        DelegateResult = Join(DelegateResult, held & HeldAddress.Block);
    }

    /// <summary>Adds what a call passes to a delegate.</summary>
    public void AddDelegateInput(HeldAddress held)
    {
        DelegateInput = Join(DelegateInput, held & HeldAddress.Block);
    }

    /// <summary>Adds what is stored in memory that no variable names.</summary>
    public void AddMemory(HeldAddress held)
    {
        Memory = Join(Memory, held & HeldAddress.Block);
    }

    private HeldAddress Join(HeldAddress old, HeldAddress added)
    {
        if ((added & ~old) != 0)
        {
            Version++;
        }

        return old | added;
    }

    private void AddTo(Dictionary<ISymbol, HeldAddress> table, ISymbol symbol, HeldAddress held)
    {
        table.TryGetValue(symbol, out var old);
        table[symbol] = Join(old, held);
    }

    private bool HasOtherName(ISymbol variable) =>
        _otherNames.Contains(variable) ||
        variable is ILocalSymbol { IsRef: true } or IParameterSymbol { RefKind: not RefKind.None };

    private static HeldAddress RoomOf(ISymbol variable)
    {
        var type = variable switch
        {
            ILocalSymbol local => local.Type,
            IParameterSymbol parameter => parameter.Type,
            _ => null
        };
        return HeldAddressTypes.Of(type) | (type is IPointerTypeSymbol ? HeldAddress.Variable : HeldAddress.None);
    }
}
