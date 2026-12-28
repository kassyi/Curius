using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// What the locals, and the context parameters of <c>Gpu.ForUnroll</c> bodies, that <see cref="MemoryUniformity"/> follows
/// refer to, and the memories each location was resolved to.
/// </summary>
internal sealed class MemoryReferences
{
    // What a local refers to: for a local of array, span or SharedMemory<T> type, the references assigned to it; for a
    // ref local or a context parameter, the locations it is bound to
    private readonly Dictionary<ISymbol, ImmutableArray<IOperation>.Builder> _sources =
        new(SymbolEqualityComparer.Default);

    // What a flow capture stands for: the values captured into it, one per branch (a conditional, a with expression),
    // each once. Keyed by the capture id alone: a graph spliced into the analysis more than once (a local function body
    // at each call) records the same operations again, and an id that two graphs share would only join their sources
    // (the safe side)
    private readonly Dictionary<CaptureId, ImmutableArray<IOperation>.Builder> _captureSources = new();

    // The captures already followed by the resolution in progress: each is walked once per resolution, which also stops
    // a capture that reaches itself
    private readonly HashSet<CaptureId> _capturesVisited = new();

    // The ref locals and context parameters bound to a location this class does not follow (a pointer): they may reach
    // any memory
    private readonly HashSet<ISymbol> _unknownTargets = new(SymbolEqualityComparer.Default);

    // The context parameters: each is another name for what it is bound to, and has no memory of its own
    private readonly HashSet<ISymbol> _contexts = new(SymbolEqualityComparer.Default);

    // The memories each location reaches, resolved on first use (after recording, when every source is known)
    private readonly Dictionary<IOperation, ImmutableArray<int>> _resolved = new();

    /// <summary><paramref name="name"/> refers to <paramref name="source"/> (a reference or a location).</summary>
    public void AddSource(ISymbol name, IOperation source)
    {
        if (!_sources.TryGetValue(name, out var sources))
        {
            sources = ImmutableArray.CreateBuilder<IOperation>();
            _sources.Add(name, sources);
        }

        sources.Add(source);
    }

    /// <summary>What <paramref name="name"/> refers to, when anything was assigned or bound to it.</summary>
    public bool TryGetSources(ISymbol name, out ImmutableArray<IOperation>.Builder sources) =>
        _sources.TryGetValue(name, out sources);

    /// <summary>
    /// <paramref name="parameter"/> is the context parameter of a <c>Gpu.ForUnroll</c> body, another name for what the call
    /// passes by <c>ref</c>.
    /// </summary>
    public void AddContext(IParameterSymbol parameter) => _contexts.Add(parameter);

    /// <summary>Whether <paramref name="parameter"/> is another name for what it is bound to.</summary>
    public bool IsContext(IParameterSymbol parameter) => _contexts.Contains(parameter);

    /// <summary><paramref name="capture"/> holds <paramref name="source"/> on one of its branches.</summary>
    public void AddCaptureSource(CaptureId capture, IOperation source)
    {
        if (!_captureSources.TryGetValue(capture, out var sources))
        {
            sources = ImmutableArray.CreateBuilder<IOperation>();
            _captureSources.Add(capture, sources);
        }

        if (!sources.Contains(source))
        {
            sources.Add(source);
        }
    }

    /// <summary>What <paramref name="capture"/> holds, when anything was captured into it.</summary>
    public bool TryGetCaptureSources(CaptureId capture, out ImmutableArray<IOperation>.Builder sources) =>
        _captureSources.TryGetValue(capture, out sources);

    /// <summary>Starts a resolution: no capture is visited yet.</summary>
    public void StartResolution() => _capturesVisited.Clear();

    /// <summary>
    /// Visits <paramref name="capture"/> in the resolution in progress; false when it was visited already.
    /// </summary>
    public bool VisitCapture(CaptureId capture) => _capturesVisited.Add(capture);

    /// <summary>
    /// <paramref name="name"/> is bound to a location that is not followed, so it may reach any memory.
    /// </summary>
    public void AddUnknownTarget(ISymbol name) => _unknownTargets.Add(name);

    /// <summary>Whether <paramref name="name"/> may reach any memory.</summary>
    public bool HasUnknownTarget(ISymbol name) => _unknownTargets.Contains(name);

    /// <summary>The memories <paramref name="operation"/> was resolved to, when it was.</summary>
    public bool TryGetResolved(IOperation operation, out ImmutableArray<int> memories) =>
        _resolved.TryGetValue(operation, out memories);

    /// <summary>Keeps the memories <paramref name="operation"/> resolves to.</summary>
    public void AddResolved(IOperation operation, ImmutableArray<int> memories) => _resolved.Add(operation, memories);
}
