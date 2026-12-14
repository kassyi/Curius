using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The spliced flow graph of a kernel or device function body (<see cref="SplicedFlowBuilder"/>), built once on first
/// use with what the liveness (<see cref="LivenessRecorder"/>) and the uniformity analysis
/// (<see cref="UniformityRecorder"/>) record on it, and shared by the validators of the method (CURI0037,
/// CURI0039 / CURI0041 / CURI0072, CURI0077).
/// </summary>
/// <param name="semanticModel">The semantic model of the tree that declares <paramref name="method"/>.</param>
/// <param name="method">The kernel or device function.</param>
internal sealed class MethodFlowGraph(SemanticModel semanticModel, MethodDeclarationSyntax method)
{
    private bool _built;
    private SplicedFlowGraph? _graph;
    private LivenessRecorder? _liveness;
    private UniformityRecorder? _uniformityRecorder;
    private bool _uniformityCreated;
    private UniformityAnalysis? _uniformity;

    /// <summary>
    /// The spliced graph of the body and the liveness events on it; none while the body does not bind (being edited), so
    /// nothing is reported then.
    /// </summary>
    public bool TryGetLiveness([NotNullWhen(true)] out SplicedFlowGraph? graph,
        [NotNullWhen(true)] out LivenessRecorder? liveness)
    {
        Build();
        graph = _graph;
        liveness = _liveness;
        return graph != null && liveness != null;
    }

    /// <summary>The uniformity analysis of the body, with the parameters of the method uniform.</summary>
    public bool TryGetUniformity([NotNullWhen(true)] out UniformityAnalysis? uniformity)
    {
        if (!_uniformityCreated)
        {
            _uniformityCreated = true;
            Build();
            if (_graph != null && _uniformityRecorder != null &&
                semanticModel.GetDeclaredSymbol<IMethodSymbol>(method) is { } symbol)
            {
                _uniformity = UniformityAnalysis.Analyze(_graph, _uniformityRecorder, semanticModel, symbol);
            }
        }

        uniformity = _uniformity;
        return uniformity != null;
    }

    /// <summary>The uniformity analysis of the body, with the parameters varying as <paramref name="masks"/> says.</summary>
    public bool TryGetUniformity(ArgumentMasks masks, [NotNullWhen(true)] out UniformityAnalysis? uniformity)
    {
        if (masks == default)
        {
            return TryGetUniformity(out uniformity);
        }

        uniformity = null;
        if (!TryCreate(semanticModel, method, out var graph) ||
            semanticModel.GetDeclaredSymbol<IMethodSymbol>(method) is not { } symbol)
        {
            return false;
        }

        uniformity = UniformityAnalysis.AnalyzeBody(graph, semanticModel, symbol, masks, CalleeCall.CreateSet());
        return true;
    }

    /// <summary>
    /// The Roslyn graph of <paramref name="body"/>: a method, operator, conversion, constructor or accessor
    /// declaration, a field or property initializer, or the expression body of a property or indexer; none when it has
    /// no body or the body does not bind (an invalid operation).
    /// </summary>
    public static bool TryCreate(SemanticModel semanticModel, SyntaxNode body,
        [NotNullWhen(true)] out ControlFlowGraph? graph)
    {
        graph = null;
        var operation = semanticModel.GetOperation(body);
        if (operation is not (IMethodBodyOperation or IConstructorBodyOperation
            or IFieldInitializerOperation or IPropertyInitializerOperation or IBlockOperation { Parent: null }))
        {
            return false;
        }

        foreach (var descendant in operation.Descendants())
        {
            if (descendant is IInvalidOperation)
            {
                return false;
            }
        }

        graph = operation switch
        {
            IMethodBodyOperation methodBody => ControlFlowGraph.Create(methodBody),
            IConstructorBodyOperation constructorBody => ControlFlowGraph.Create(constructorBody),
            IFieldInitializerOperation fieldInitializer => ControlFlowGraph.Create(fieldInitializer),
            IPropertyInitializerOperation propertyInitializer => ControlFlowGraph.Create(propertyInitializer),
            _ => ControlFlowGraph.Create((IBlockOperation)operation)
        };
        return true;
    }

    // The spliced graph, once, with both recorders
    private void Build()
    {
        if (_built)
        {
            return;
        }

        _built = true;
        if (!TryCreate(semanticModel, method, out var graph) ||
            semanticModel.GetDeclaredSymbol<IMethodSymbol>(method) is not { } symbol)
        {
            return;
        }

        _liveness = new LivenessRecorder(semanticModel, method);
        _uniformityRecorder = new UniformityRecorder(symbol, default);
        _graph = SplicedFlowBuilder.Build(graph, semanticModel,
            ImmutableArray.Create<IFlowRecorder>(_liveness, _uniformityRecorder));
    }
}
