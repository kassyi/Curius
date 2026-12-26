using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The value indices that <see cref="UniformityRecorder"/> gives the locals, parameters, flow captures and local
/// function results that the graph writes. The memory continues the same numbering (<see cref="MemoryValues"/>).
/// </summary>
/// <param name="recorder">The recorder whose value count the next index is.</param>
internal sealed class UniformityValues(UniformityRecorder recorder)
{
    private readonly Dictionary<ISymbol, int> _symbols = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<(ControlFlowGraph Graph, CaptureId Id), int> _captures = new();

    // The flow captures whose members a write names, by the reference in that write
    private readonly Dictionary<IFlowCaptureReferenceOperation, int> _captureRoots = new();

    // The locals and parameters that a flow capture refers to by reference (each branch of a ref conditional)
    private readonly Dictionary<(ControlFlowGraph Graph, CaptureId Id), ImmutableArray<ISymbol>.Builder>
        _captureAliases = new();

    // The same, by the reference of a write that names a member of the capture
    private readonly Dictionary<IFlowCaptureReferenceOperation, ImmutableArray<ISymbol>.Builder> _rootAliases = new();

    // Property or indexer targets captured before a conditional assignment (such as `??=`)
    private readonly Dictionary<(ControlFlowGraph Graph, CaptureId Id), IPropertyReferenceOperation>
        _capturedProperties = new();

    // The result of each local function call whose body is spliced where it is called
    private readonly Dictionary<SyntaxNode, int> _results = new();

    // The value of every flow capture definition: a capture refers to what each of them refers to (a write through it
    // changes those)
    private readonly Dictionary<(ControlFlowGraph Graph, CaptureId Id), ImmutableArray<IOperation>.Builder>
        _captureDefinitions = new();

    // The locations each ref local is bound to, by every statement that binds it (ref int r = ref k; r = ref j;), and the
    // context parameter of each Gpu.ForUnroll body, by the call
    private readonly Dictionary<ISymbol, ImmutableArray<(IOperation Value, ControlFlowGraph Graph)>.Builder>
        _refBindings = new(SymbolEqualityComparer.Default);

    // The locations whose address the method takes, until Complete says which variables they are
    private readonly ImmutableArray<(IOperation Location, ControlFlowGraph Graph)>.Builder _exposedLocations =
        ImmutableArray.CreateBuilder<(IOperation Location, ControlFlowGraph Graph)>();

    // Every write target, resolved once the whole graph is recorded
    private readonly ImmutableArray<PendingWrite>.Builder _pendingWrites = ImmutableArray.CreateBuilder<PendingWrite>();

    // The calls that may write through an address they were given (UniformityWrites.PassesAddress): they write every
    // address-exposed variable, whose set Complete knows
    private readonly ImmutableArray<UniformityNode>.Builder _addressWrites =
        ImmutableArray.CreateBuilder<UniformityNode>();

    private readonly HashSet<IOperation> _addressCalls = new();

    // The resolved target of a write, by the target and whether the write binds a ref local (the same target resolves
    // differently for ref r = ref x and r = x)
    private readonly Dictionary<(IOperation Target, bool IsRebind), WriteTarget> _resolved = new();

    private readonly Dictionary<ISymbol, ImmutableArray<ISymbol>> _aliases = new(SymbolEqualityComparer.Default);

    private readonly Dictionary<ISymbol, bool> _followed = new(SymbolEqualityComparer.Default);

    private readonly ImmutableArray<int>.Builder _contextTargets = ImmutableArray.CreateBuilder<int>();

    private bool _completed;

    /// <summary>A write to <paramref name="Target"/>, recorded at <paramref name="Node"/>, whose symbols are not known yet.</summary>
    private readonly record struct PendingWrite(UniformityNode Node, IOperation Target, ControlFlowGraph Graph,
        bool IsRebind);

    /// <summary>
    /// The locals and parameters whose address the method takes (<c>&amp;x</c>, <c>ref</c> / <c>out</c> / <c>in</c>
    /// arguments, a <c>ref</c> binding): a write that the analysis cannot resolve may reach any of them. Known after
    /// <see cref="Complete"/>.
    /// </summary>
    public ImmutableArray<ISymbol> AddressExposed { get; private set; } = ImmutableArray<ISymbol>.Empty;

    /// <summary>
    /// The variables written through the context parameter of a <c>Gpu.ForUnroll</c> body. Known after
    /// <see cref="Complete"/>.
    /// </summary>
    public ImmutableArray<int> ContextTargets { get; private set; } = ImmutableArray<int>.Empty;

    /// <summary>The number of values: locals, parameters, flow captures and local function results.</summary>
    public int Count => _symbols.Count + _captures.Count + _results.Count;

    /// <summary>The value index of a local or parameter, when the graph writes it.</summary>
    public bool TryGetValue(ISymbol symbol, out int index) => _symbols.TryGetValue(symbol, out index);

    /// <summary>The local, parameter or struct type (for <c>this</c>) of each value index that has one.</summary>
    public Dictionary<int, ISymbol> GetSymbols()
    {
        var symbols = new Dictionary<int, ISymbol>(_symbols.Count);
        foreach (var pair in _symbols)
        {
            symbols.Add(pair.Value, pair.Key);
        }

        return symbols;
    }

    /// <summary>
    /// The value index of the result of a local function call, when its body is spliced where it is called, or of a body
    /// that becomes a delegate, by its syntax.
    /// </summary>
    public bool TryGetResult(SyntaxNode call, out int index) => _results.TryGetValue(call, out index);

    /// <summary>The value index of a flow capture, when the graph writes it.</summary>
    public bool TryGetCapture(ControlFlowGraph graph, CaptureId id, out int index) =>
        _captures.TryGetValue((graph, id), out index);

    /// <summary>The value index of a flow capture, given one on first use.</summary>
    public int ValueOf(ControlFlowGraph graph, CaptureId id)
    {
        if (!_captures.TryGetValue((graph, id), out var index))
        {
            index = recorder.ValueCount;
            _captures.Add((graph, id), index);
        }

        return index;
    }

    /// <summary>
    /// The value index of the flow capture that <paramref name="reference"/> names as the struct a write changes, kept
    /// for the reference.
    /// </summary>
    public int CaptureRootOf(IFlowCaptureReferenceOperation reference, ControlFlowGraph graph)
    {
        var index = ValueOf(graph, reference.Id);
        _captureRoots[reference] = index;
        if (_captureAliases.TryGetValue((graph, reference.Id), out var aliases))
        {
            _rootAliases[reference] = aliases;
        }

        return index;
    }

    /// <summary>
    /// <paramref name="symbol"/> is what the flow capture <paramref name="id"/> refers to on one of its branches (a ref
    /// conditional), given a value index.
    /// </summary>
    public void AddCaptureAlias(ControlFlowGraph graph, CaptureId id, ISymbol symbol)
    {
        if (!_captureAliases.TryGetValue((graph, id), out var aliases))
        {
            aliases = ImmutableArray.CreateBuilder<ISymbol>();
            _captureAliases.Add((graph, id), aliases);
        }

        if (!aliases.AsStackEnumerable().Any(symbol, static (alias, target) => alias.IsEqualTo(target)))
        {
            aliases.Add(symbol);
        }

        ValueOf(symbol);
    }

    /// <summary>The locals and parameters that the capture <paramref name="reference"/> names refers to.</summary>
    public ImmutableArray<ISymbol> GetRootAliases(IFlowCaptureReferenceOperation reference) =>
        _rootAliases.TryGetValue(reference, out var aliases) ? aliases.ToImmutable() : ImmutableArray<ISymbol>.Empty;

    /// <summary>The value index that <see cref="CaptureRootOf"/> kept for <paramref name="reference"/>.</summary>
    public bool TryGetCaptureRoot(IFlowCaptureReferenceOperation reference, out int index) =>
        _captureRoots.TryGetValue(reference, out index);

    /// <summary>The value of every definition of the flow capture <paramref name="id"/>.</summary>
    public ImmutableArray<IOperation> GetCaptureDefinitions(ControlFlowGraph graph, CaptureId id) =>
        _captureDefinitions.TryGetValue((graph, id), out var definitions)
            ? definitions.ToImmutable()
            : ImmutableArray<IOperation>.Empty;

    /// <summary>Records that the flow capture <paramref name="id"/> holds <paramref name="value"/> on one path.</summary>
    public void AddCaptureDefinition(ControlFlowGraph graph, CaptureId id, IOperation value)
    {
        if (!_captureDefinitions.TryGetValue((graph, id), out var definitions))
        {
            definitions = ImmutableArray.CreateBuilder<IOperation>();
            _captureDefinitions.Add((graph, id), definitions);
        }

        definitions.Add(value);
    }

    /// <summary>Whether <paramref name="symbol"/> is another name for the locations it is bound to.</summary>
    public bool HasRefBinding(ISymbol symbol) => _refBindings.ContainsKey(symbol);

    /// <summary>The locations that <paramref name="reference"/> is bound to, and the graphs they are in.</summary>
    public ImmutableArray<(IOperation Value, ControlFlowGraph Graph)> GetRefBindings(ISymbol reference) =>
        _refBindings.TryGetValue(reference, out var bindings)
            ? bindings.ToImmutable()
            : ImmutableArray<(IOperation Value, ControlFlowGraph Graph)>.Empty;

    /// <summary>
    /// Records <c>ref int r = ref value</c> (or <c>r = ref value</c>), or <c>Gpu.ForUnroll(ref value, ...)</c> for the
    /// first parameter of its body, which binds <paramref name="reference"/>.
    /// </summary>
    public void AddRefBinding(ISymbol reference, IOperation value, ControlFlowGraph graph)
    {
        if (!_refBindings.TryGetValue(reference, out var bindings))
        {
            bindings = ImmutableArray.CreateBuilder<(IOperation Value, ControlFlowGraph Graph)>();
            _refBindings.Add(reference, bindings);
        }

        bindings.Add((value, graph));
    }

    /// <summary>The variables that <paramref name="reference"/> refers to (see <see cref="UniformityWriteTargets"/>).</summary>
    public ImmutableArray<ISymbol> GetRefAliases(ISymbol reference)
    {
        if (!_completed)
        {
            return ImmutableArray<ISymbol>.Empty;
        }

        if (!_aliases.TryGetValue(reference, out var aliases))
        {
            aliases = UniformityWriteTargets.GetAliases(reference, this);
            _aliases.Add(reference, aliases);
        }

        return aliases;
    }

    /// <summary>
    /// Whether the analysis knows everything that the context parameter <paramref name="reference"/> may name
    /// (<see cref="FollowedLocations"/>).
    /// </summary>
    public bool IsFollowed(ISymbol reference)
    {
        if (!_completed)
        {
            return false;
        }

        if (!_followed.TryGetValue(reference, out var followed))
        {
            followed = FollowedLocations.IsFollowed(reference, this);
            _followed.Add(reference, followed);
        }

        return followed;
    }

    /// <summary>Records that the method takes the address of <paramref name="location"/>.</summary>
    public void AddAddressExposed(IOperation location, ControlFlowGraph graph) =>
        _exposedLocations.Add((location, graph));

    /// <summary>Records a write to <paramref name="target"/>, which <see cref="Complete"/> resolves.</summary>
    public void AddPendingWrite(UniformityNode node, IOperation target, ControlFlowGraph graph, bool isRebind) =>
        _pendingWrites.Add(new PendingWrite(node, target, graph, isRebind));

    /// <summary>
    /// Records that <paramref name="call"/>, evaluated at <paramref name="node"/>, may write through an address it was
    /// given: it writes every variable whose address the method takes, which <see cref="Complete"/> marks.
    /// </summary>
    public void AddAddressWrite(UniformityNode node, IOperation call)
    {
        _addressWrites.Add(node);
        _addressCalls.Add(call);
    }

    /// <summary>Whether <paramref name="call"/> was recorded by <see cref="AddAddressWrite"/>.</summary>
    public bool WritesThroughAddress(IOperation call) => _addressCalls.Contains(call);

    /// <summary>
    /// What a write to <paramref name="target"/> changes: the answer of <see cref="Complete"/>, or, for a target that was
    /// not recorded at a node, a new one by the same table.
    /// </summary>
    public WriteTarget GetWriteTarget(IOperation target, ControlFlowGraph graph, bool isRebind)
    {
        if (_resolved.TryGetValue((target, isRebind), out var resolved))
        {
            return resolved;
        }

        resolved = UniformityWriteTargets.Resolve(target, graph, this, isRebind);
        if (_completed)
        {
            _resolved[(target, isRebind)] = resolved;
        }

        return resolved;
    }

    /// <summary>
    /// Resolves every write recorded so far, once the whole graph is recorded: a flow capture or a ref local can be
    /// recorded after a write that names it, so the symbols a write changes are known only now. It gives each its value
    /// index and marks it written at the node of the write.
    /// </summary>
    public void Complete()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        var exposed = ImmutableArray.CreateBuilder<ISymbol>();
        foreach (var (location, graph) in _exposedLocations)
        {
            foreach (var symbol in UniformityWriteTargets.GetRoots(location, graph, this))
            {
                if (!exposed.AsStackEnumerable().Any(symbol, static (e, s) => e.IsEqualTo(s)))
                {
                    exposed.Add(symbol);
                }
            }
        }

        AddressExposed = exposed.ToImmutable();
        foreach (var write in _pendingWrites)
        {
            var resolved = UniformityWriteTargets.Resolve(write.Target, write.Graph, this, write.IsRebind);
            _resolved[(write.Target, write.IsRebind)] = resolved;
            foreach (var symbol in resolved.Symbols)
            {
                UniformityWrites.AddWritten(write.Node, ValueOf(symbol));
            }

            if (resolved.Unresolved)
            {
                foreach (var symbol in AddressExposed)
                {
                    UniformityWrites.AddWritten(write.Node, ValueOf(symbol));
                }
            }

            foreach (var symbol in resolved.ContextUnresolved ? AddressExposed : resolved.ContextSymbols)
            {
                var value = ValueOf(symbol);
                if (!write.Node.ContextWritten.Contains(value))
                {
                    write.Node.ContextWritten.Add(value);
                }

                if (!_contextTargets.Contains(value))
                {
                    _contextTargets.Add(value);
                }
            }
        }

        ContextTargets = _contextTargets.ToImmutable();
        _pendingWrites.Clear();
        foreach (var node in _addressWrites)
        {
            foreach (var symbol in AddressExposed)
            {
                UniformityWrites.AddWritten(node, ValueOf(symbol));
            }
        }

        _addressWrites.Clear();
    }

    /// <summary>Records a captured property or indexer reference for <paramref name="id"/> in <paramref name="graph"/>.</summary>
    public void RecordCapturedProperty(ControlFlowGraph graph, CaptureId id, IPropertyReferenceOperation property) =>
        _capturedProperties[(graph, id)] = property;

    /// <summary>Gets the captured property or indexer reference for <paramref name="id"/> in <paramref name="graph"/>, if any.</summary>
    public bool TryGetCapturedProperty(ControlFlowGraph graph, CaptureId id,
        [NotNullWhen(true)] out IPropertyReferenceOperation? property) =>
        _capturedProperties.TryGetValue((graph, id), out property);

    /// <summary>The value index of a local or parameter, given one on first use.</summary>
    public int ValueOf(ISymbol symbol)
    {
        if (!_symbols.TryGetValue(symbol, out var index))
        {
            index = recorder.ValueCount;
            _symbols.Add(symbol, index);
        }

        return index;
    }

    /// <summary>The value index of the result of a local function call, given one on first use.</summary>
    public int ResultOf(SyntaxNode call)
    {
        if (!_results.TryGetValue(call, out var index))
        {
            index = recorder.ValueCount;
            _results.Add(call, index);
        }

        return index;
    }
}
