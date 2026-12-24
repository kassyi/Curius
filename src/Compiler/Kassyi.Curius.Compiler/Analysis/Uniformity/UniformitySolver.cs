using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Solves the variance of the values and the influence regions of the branches of a <see cref="UniformityAnalysis"/>:
/// the forward data flow and the regions, alternately until neither grows, and what each write does to the state.
/// </summary>
internal sealed class UniformitySolver(UniformityState state)
{
    // The influence regions of the branches
    private readonly UniformityRegions _regions = new(state);

    // The values fixed as uniform during EvaluateWithUniformParameters
    private HashSet<int>? _uniformValues;

    private UniformityDelegateReplay? _replay;

    // The state at the start of each node when every context parameter is followed (Solve); null in a method without one
    private ThreadVariance[][]? _followedIn;

    // The state of _followedIn inside the node that RunNode runs
    private ThreadVariance[] _followed = [];

    private UniformityDelegateReplay Replay => _replay ??= new UniformityDelegateReplay(state, this, _regions);

    /// <summary>Whether the value <paramref name="index"/> is fixed as uniform (<see cref="EvaluateWithUniformParameters"/>).</summary>
    public bool IsFixedAsUniform(int index) => _uniformValues != null && _uniformValues.Contains(index);

    /// <summary>Solves the values and the regions of the graph.</summary>
    /// <remarks>
    /// The body of <c>Gpu.ForUnroll(ref sum, 0, 4, (ref s, i) =&gt; s += i)</c> names <c>sum</c> by its context parameter
    /// <c>s</c>. Everything reads the parameter as thread-variant, so a write to <c>sum</c> that the analysis misses has no
    /// effect on what is read through <c>s</c>. That alone would make <c>sum</c> thread-variant after <c>s += i</c>. So the
    /// graph is solved first with each context parameter read as the variables it names, and the result adds to those
    /// variables only.
    /// </remarks>
    public void Solve()
    {
        _followedIn = null;
        if (state.Recorder.HasContexts)
        {
            state.Reader.FollowsContexts = true;
            try
            {
                SolveFlow();
            }
            finally
            {
                state.Reader.FollowsContexts = false;
            }

            _followedIn = state.In;
            _followed = new ThreadVariance[state.Recorder.ValueCount];
        }

        SolveFlow();
    }

    // The forward data flow and the influence regions, alternately until the regions stop growing; both only grow
    private void SolveFlow()
    {
        var count = state.NodeCount;
        var values = state.Recorder.ValueCount;
        state.In = new ThreadVariance[count][];
        for (var i = 0; i < count; i++)
        {
            state.In[i] = new ThreadVariance[values];
        }

        state.Region = new ThreadVariance[count];
        state.Branch = new ThreadVariance[count];
        _regions.Reset(count);

        var current = new ThreadVariance[values];
        do
        {
            Propagate(current);
        } while (_regions.Update(this, current));
    }

    /// <summary>The variance of every value at the end of <paramref name="node"/>, into <paramref name="current"/>.</summary>
    public void RunNode(int node, ThreadVariance[] current)
    {
        state.In[node].AsSpan().CopyTo(current);
        if (_followedIn is not { } followedIn)
        {
            RunEvents(node, current, isReplay: false);
            return;
        }

        followedIn[node].AsSpan().CopyTo(_followed);
        AddContextTargets(current);
        foreach (var flowEvent in state.NodeAt(node).Events)
        {
            RunEvent(flowEvent, node, current, isReplay: false);
            RunFollowed(flowEvent, node);
            AddContextTargets(current);
        }
    }

    // The event on the followed state; it records nothing, as the solution of the graph is the other one
    private void RunFollowed(in UniformityEvent flowEvent, int node)
    {
        var (observed, siteMasks) = (state.Observed, state.SiteMasks);
        (state.Observed, state.SiteMasks) = (null, null);
        state.Reader.FollowsContexts = true;
        try
        {
            RunEvent(flowEvent, node, _followed, isReplay: false);
        }
        finally
        {
            state.Reader.FollowsContexts = false;
            (state.Observed, state.SiteMasks) = (observed, siteMasks);
        }
    }

    // The variables that the context parameters name are also as variant as the followed state says
    private void AddContextTargets(ThreadVariance[] current)
    {
        foreach (var value in state.Recorder.ContextTargets)
        {
            current[value] |= _followed[value];
        }
    }

    /// <summary>
    /// What the events of <paramref name="node"/> do to <paramref name="current"/>; while the bodies of a delegate call
    /// are run again (<paramref name="isReplay"/>), a delegate call in them adds nothing but the results, as its bodies
    /// are run with them, and the barrier sites and the memory are left alone.
    /// </summary>
    public void RunEvents(int node, ThreadVariance[] current, bool isReplay)
    {
        foreach (var flowEvent in state.NodeAt(node).Events)
        {
            RunEvent(flowEvent, node, current, isReplay);
        }
    }

    private void RunEvent(in UniformityEvent flowEvent, int node, ThreadVariance[] current, bool isReplay)
    {
        switch (flowEvent)
        {
            case { Kind: UniformityEventKind.Define }:
                current[flowEvent.Value] = IsFixedAsUniform(flowEvent.Value)
                    ? ThreadVariance.Uniform
                    : flowEvent.Variance;
                break;
            case { Kind: UniformityEventKind.Bind, Operation: { } bound, Graph: { } boundGraph }:
                current[flowEvent.Value] = state.Reader.Evaluate(bound, boundGraph, current);
                break;
            case
            {
                Kind: UniformityEventKind.BindLambdaResult, Operation: { } returned, Graph: { } returnedGraph,
                Opaque: { } lambda
            }:
                current[flowEvent.Value] = state.Reader.EvaluateWithUniformParameters(
                    state.Recorder.GetResultParameters(lambda),
                    returned,
                    returnedGraph,
                    current
                );
                break;
            case { Kind: UniformityEventKind.Write, Operation: { } operation, Graph: { } graph }:
                ApplyWrite(operation, graph, current, flowEvent.Opaque);
                break;
            case { Kind: UniformityEventKind.Observe, Operation: { } observed, Graph: { } observedGraph }
                when state.Observed != null:
                state.Reader.Evaluate(observed, observedGraph, current);
                break;
            case
            {
                Kind: UniformityEventKind.DelegateCall, Operation: { } delegateCall, Graph: { } delegateGraph
            }:
                RunDelegateCall(delegateCall, delegateGraph, node, current, isReplay);
                break;
            case { Kind: UniformityEventKind.Site, Operation: { } callOperation, Graph: { } callGraph }
                when state.SiteMasks != null && !isReplay:
                state.Barriers.RecordSiteMasks(callOperation, callGraph, current,
                    flowEvent.Site ?? callOperation.Syntax);
                break;
            case { Kind: UniformityEventKind.MemoryWrite or UniformityEventKind.MemorySync or UniformityEventKind.MemoryCall }
                when !isReplay:
                state.Recorder.Memory.Apply(flowEvent, current, state.Reader, state.Model.Compilation);
                break;
        }
    }

    private void RunDelegateCall(IOperation operation, ControlFlowGraph graph, int node, ThreadVariance[] current,
        bool isReplay)
    {
        state.Recorder.DelegateCalls.TryGet(operation, out var call);
        if (call != null && isReplay)
        {
            UniformityDelegateReplay.AddToCarriers(call, current);
        }
        else if (call != null)
        {
            Replay.Run(call, current);
        }

        // After the bodies ran: what a predicate returns here decides how many elements a StackLinq terminal reads. The
        // callers of this method need the reach also of a delegate that has no body here (a parameter)
        var reach = state.Reader.GetDelegateReach(operation, graph, current);
        state.DelegateReach |= reach | state.Region[node];
        if (call != null)
        {
            UniformityDelegateReplay.AddReach(call, reach, current);
        }
    }

    /// <summary>Records the variance of every expression the graph evaluates, from the solved state.</summary>
    public void Observe()
    {
        state.Observed = new Dictionary<SyntaxNode, ThreadVariance>();
        var current = new ThreadVariance[state.Recorder.ValueCount];
        for (var node = 0; node < state.NodeCount; node++)
        {
            RunNode(node, current);
            if (state.Graph.Nodes[node] is { Condition: { } condition, Graph: { } graph })
            {
                state.Reader.Evaluate(condition, graph, current);
            }
        }
    }

    /// <summary>
    /// The variance that the flow observed for <paramref name="expression"/> itself, unwrapping parentheses; false when
    /// the flow did not evaluate it (<see cref="GetObservedVariance"/> then takes the evaluated parts it has, or uniform).
    /// </summary>
    public bool TryGetObservedVariance(SyntaxNode expression, out ThreadVariance variance)
    {
        if (state.Observed == null)
        {
            Observe();
        }

        if (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.UnwrapParentheses();
        }

        variance = ThreadVariance.Uniform;
        return state.Observed != null && state.Observed.TryGetValue(expression, out variance);
    }

    /// <summary>The observed variance of <paramref name="expression"/>, unwrapping parentheses.</summary>
    public ThreadVariance GetObservedVariance(SyntaxNode expression)
    {
        if (state.Observed == null)
        {
            Observe();
        }

        if (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.UnwrapParentheses();
        }

        if (state.Observed != null && state.Observed.TryGetValue(expression, out var variance))
        {
            return variance;
        }

        var combined = ThreadVariance.Uniform;
        if (state.Observed != null)
        {
            foreach (var node in expression.DescendantNodes())
            {
                if (state.Observed.TryGetValue(node, out var childVariance))
                {
                    combined |= childVariance;
                }
            }
        }

        return combined;
    }

    /// <summary>
    /// The variance of <paramref name="expression"/> when <paramref name="uniformParameters"/> are taken as uniform.
    /// </summary>
    public ThreadVariance EvaluateWithUniformParameters(SyntaxNode expression,
        ImmutableArray<IParameterSymbol> uniformParameters)
    {
        var uniformValues = new HashSet<int>();
        foreach (var parameter in uniformParameters)
        {
            if (state.Recorder.TryGetValue(parameter, out var index))
            {
                uniformValues.Add(index);
            }
        }

        var (savedIn, savedRegion, savedBranch, savedObserved) = (state.In, state.Region, state.Branch, state.Observed);
        var savedFollowedIn = _followedIn;
        _uniformValues = uniformValues;
        try
        {
            Solve();
            Observe();
            return GetObservedVariance(expression);
        }
        finally
        {
            _uniformValues = null;
            _followedIn = savedFollowedIn;
            (state.In, state.Region, state.Branch, state.Observed) = (savedIn, savedRegion, savedBranch, savedObserved);
        }
    }

    // A member of a flow capture written: the capture, and the locals a ref conditional lets it refer to, keep their
    // other members, so the write only adds to them
    private void AddToCaptureRoot(IFlowCaptureReferenceOperation capture, ThreadVariance variance,
        ThreadVariance[] current)
    {
        var recorder = state.Recorder;
        if (recorder.TryGetCaptureRoot(capture, out var captured))
        {
            current[captured] |= variance;
        }

        foreach (var alias in recorder.GetCaptureRootAliases(capture))
        {
            if (recorder.TryGetValue(alias, out var index))
            {
                current[index] |= variance;
            }
        }
    }

    /// <summary>Whether <paramref name="symbol"/> is declared inside <paramref name="scope"/>.</summary>
    public static bool IsDeclaredIn(ISymbol symbol, SyntaxNode scope) =>
        symbol.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .Any(scope, static (reference, s) =>
                reference.SyntaxTree == s.SyntaxTree && s.Span.Contains(reference.Span)
            );

    private void Propagate(ThreadVariance[] current)
    {
        bool changed;
        do
        {
            changed = false;
            for (var node = 0; node < state.NodeCount; node++)
            {
                RunNode(node, current);
                foreach (var successor in state.Successors[node])
                {
                    changed |= Merge(state.In[successor], current);
                }
            }
        } while (changed);
    }

    /// <summary>Adds <paramref name="values"/> to <paramref name="target"/>; whether <paramref name="target"/> changed.</summary>
    public static bool Merge(ThreadVariance[] target, ThreadVariance[] values)
    {
        var changed = false;
        for (var value = 0; value < values.Length; value++)
        {
            var merged = target[value] | values[value];
            if (merged != target[value])
            {
                target[value] = merged;
                changed = true;
            }
        }

        return changed;
    }

    private void ApplyWrite(IOperation operation, ControlFlowGraph graph, ThreadVariance[] current, SyntaxNode? opaque)
    {
        switch (operation)
        {
            case IFlowCaptureOperation capture: WriteCapture(capture, graph, current); break;
            case IDeconstructionAssignmentOperation deconstruction:
                Deconstruct(deconstruction.Target, deconstruction.Value, graph, current, opaque); break;
            case ISimpleAssignmentOperation assignment: WriteSimple(assignment, graph, current, opaque); break;
            case ICompoundAssignmentOperation compound: WriteCompound(compound, graph, current, opaque); break;
            case IIncrementOrDecrementOperation increment: WriteIncrement(increment, graph, current, opaque); break;
            case IInvocationOperation invocation: WriteArguments(invocation, graph, current, opaque); break;
            case IObjectCreationOperation creation: WriteCreationArguments(creation, graph, current, opaque); break;
            case IIsPatternOperation pattern: WritePattern(pattern, graph, current, opaque); break;
        }
    }

    // The locals that a pattern declares hold the value it tests (a pattern that reads a member through a body adds what
    // the body may read). A pattern in a lambda body reads the parameters of the lambda as uniform, as an assignment to a
    // local the body declares does (EvaluateAssigned)
    private void WritePattern(IIsPatternOperation pattern, ControlFlowGraph graph, ThreadVariance[] current,
        SyntaxNode? opaque)
    {
        var locals = UniformityPatterns.GetDesignations(pattern.Pattern, out var readsThroughCall);
        var variance = opaque != null && state.Recorder.GetLambdaParameters(opaque) is { IsEmpty: false } parameters
            ? state.Reader.EvaluateWithUniformParameters(parameters, pattern.Value, graph, current)
            : state.Reader.Evaluate(pattern.Value, graph, current);
        if (readsThroughCall)
        {
            variance |= ThreadVariance.Block;
        }

        foreach (var local in locals)
        {
            if (state.Recorder.TryGetValue(local, out var index))
            {
                current[index] |= variance;
            }
        }
    }

    private void WriteCapture(IFlowCaptureOperation capture, ControlFlowGraph graph, ThreadVariance[] current) =>
        current[state.Recorder.ValueOf(graph, capture.Id)] = state.Reader.Evaluate(capture.Value, graph, current);

    // Assigning through a ref local writes the variable it refers to, and every variable the ref local is bound to
    // (UniformityWriteTargets)
    private void WriteSimple(ISimpleAssignmentOperation assignment, ControlFlowGraph graph, ThreadVariance[] current,
        SyntaxNode? opaque)
    {
        var rebinds = assignment.IsRef || assignment.Target is not ILocalReferenceOperation { Local.IsRef: true };
        var target = assignment.Target is IFlowCaptureReferenceOperation captureRef &&
                     assignment.Syntax.IsKind(SyntaxKind.CoalesceAssignmentExpression) &&
                     state.Recorder.TryGetCapturedProperty(graph, captureRef.Id, out var capturedProperty)
            ? capturedProperty
            : assignment.Target;
        var assigned = EvaluateAssigned(target, assignment.Value, graph, current, opaque);
        Assign(target, assigned, rebinds, current, opaque, graph, assignment.IsRef);
    }

    private void WriteCompound(ICompoundAssignmentOperation compound, ControlFlowGraph graph, ThreadVariance[] current,
        SyntaxNode? opaque) =>
        Assign(compound.Target, EvaluateAssigned(compound.Target, compound, graph, current, opaque), strong: true,
            current, opaque, graph);

    private void WriteIncrement(IIncrementOrDecrementOperation increment, ControlFlowGraph graph,
        ThreadVariance[] current, SyntaxNode? opaque) =>
        Assign(increment.Target, EvaluateAssigned(increment.Target, increment, graph, current, opaque),
            strong: true, current, opaque, graph);

    // The value assigned to a local that a lambda body declares is read with the parameters of the lambda, and of the
    // lambdas that enclose it, as uniform, as the result of the lambda is: the call that takes the lambda decides what
    // it passes them. A write to anything the body does not declare keeps them thread-variant, since it is what the
    // call passes in.
    private ThreadVariance EvaluateAssigned(IOperation target, IOperation value, ControlFlowGraph graph,
        ThreadVariance[] current, SyntaxNode? opaque)
    {
        if (opaque != null &&
            state.Recorder.GetWriteTarget(target, graph, isRebind: false) is { Symbols: { Length: 1 } symbols } &&
            symbols[0] is ILocalSymbol local &&
            IsDeclaredIn(local, opaque) &&
            state.Recorder.GetLambdaParameters(opaque) is { IsEmpty: false } parameters)
        {
            return state.Reader.EvaluateWithUniformParameters(parameters, value, graph, current);
        }

        return state.Reader.Evaluate(value, graph, current);
    }

    // (a, b) = (x, y): each element from its own value when both sides are tuples, from the whole value otherwise. C#
    // reads every value before it writes the first target, which (a, b) = (b, a) depends on
    private void Deconstruct(IOperation target, IOperation value, ControlFlowGraph graph, ThreadVariance[] current,
        SyntaxNode? opaque)
    {
        var writes = ImmutableArray.CreateBuilder<(IOperation Target, ThreadVariance Variance)>();
        CollectDeconstructed(target, value, graph, current, writes);
        foreach (var (written, variance) in writes)
        {
            AssignAll(written, variance, graph, current, opaque);
        }
    }

    private void CollectDeconstructed(IOperation target, IOperation value, ControlFlowGraph graph,
        ThreadVariance[] current, ImmutableArray<(IOperation Target, ThreadVariance Variance)>.Builder writes)
    {
        target = target is IDeclarationExpressionOperation declaration ? declaration.Expression : target;
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        if (target is ITupleOperation targets && value is ITupleOperation values &&
            values.Elements.Length == targets.Elements.Length)
        {
            for (var i = 0; i < targets.Elements.Length; i++)
            {
                CollectDeconstructed(targets.Elements[i], values.Elements[i], graph, current, writes);
            }

            return;
        }

        writes.Add((target, state.Reader.Evaluate(value, graph, current)));
    }

    // The parameter of a spliced body holds what the call leaves in its argument; a call whose body is not spliced (a
    // recursive call) may leave anything
    private void WriteLocalFunctionArguments(IInvocationOperation invocation, ControlFlowGraph graph,
        ThreadVariance[] current, SyntaxNode? opaque)
    {
        var recorder = state.Recorder;
        var spliced = recorder.TryGetResult(invocation.Syntax, out _);
        var parameters = invocation.TargetMethod.OriginalDefinition.Parameters;
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is not { RefKind: RefKind.Ref or RefKind.Out } parameter)
            {
                continue;
            }

            var written = spliced && recorder.TryGetValue(parameters[parameter.Ordinal], out var index)
                ? current[index]
                : ThreadVariance.Block;
            var target =
                argument.Value is IDeclarationExpressionOperation declared ? declared.Expression : argument.Value;
            Assign(target, written, strong: parameter.RefKind == RefKind.Out, current, opaque, graph);
        }
    }

    private void AssignAll(IOperation target, ThreadVariance variance, ControlFlowGraph graph, ThreadVariance[] current,
        SyntaxNode? opaque)
    {
        target = target is IDeclarationExpressionOperation declaration ? declaration.Expression : target;
        if (target is ITupleOperation tuple)
        {
            foreach (var element in tuple.Elements)
            {
                AssignAll(element, variance, graph, current, opaque);
            }

            return;
        }

        Assign(target, variance, strong: true, current, opaque, graph);
    }

    // M(ref x), M(out y): what the callee writes through them, thread-variant when its summary says so (a device
    // function), when the intrinsic returns a thread-variant value (an atomic), the call goes through a delegate or the
    // method runs a delegate of its own accord (the context of Gpu.GridStrideLoop), or when any argument is (any other
    // method); what a local function body spliced at the call left in its parameters; an out argument is always written
    private void WriteArguments(IInvocationOperation invocation, ControlFlowGraph graph, ThreadVariance[] current,
        SyntaxNode? opaque)
    {
        WriteThroughAddress(invocation, current);
        if (invocation.TargetMethod.MethodKind == MethodKind.LocalFunction)
        {
            WriteLocalFunctionArguments(invocation, graph, current, opaque);
            return;
        }

        var reader = state.Reader;
        CalleeVariance? summary =
            reader.TryGetSummarizedCallee(invocation.TargetMethod, out var callee, out var declaration)
                ? reader.GetCallVariance(callee, declaration, invocation, graph, current)
                : null;
        var written = summary?.ByReference ??
                      (UniformityValueReader.IsThreadVariantCall(invocation.TargetMethod)
                          ? ThreadVariance.Block
                          : reader.EvaluateOperands(invocation, graph, current) |
                            reader.GetDelegateReach(invocation, graph, current));

        // A member of a struct writes its receiver through this: the receiver keeps what the member did not write
        if (summary is { } called && UniformityWrites.WritesReceiver(invocation) && invocation.Instance is { } receiver)
        {
            Assign(receiver, called.This, strong: false, current, opaque, graph);
        }

        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out)
            {
                var target = argument.Value is IDeclarationExpressionOperation declared
                    ? declared.Expression
                    : argument.Value;
                Assign(target, written, strong: argument.Parameter.RefKind == RefKind.Out, current, opaque, graph);
            }
        }
    }

    private void WriteCreationArguments(IObjectCreationOperation creation, ControlFlowGraph graph,
        ThreadVariance[] current, SyntaxNode? opaque)
    {
        WriteThroughAddress(creation, current);
        if (creation.Constructor is not { } constructor)
        {
            return;
        }

        var reader = state.Reader;
        CalleeVariance? summary = reader.TryGetSummarizedCallee(constructor, out var callee, out var declaration)
            ? reader.GetCalleeSummary(callee, declaration, reader.GetArgumentMasks(creation.Arguments, graph, current))
            : null;
        var written = summary?.ByReference ?? EvaluateCreationOperands(creation.Arguments, graph, current);
        foreach (var argument in creation.Arguments)
        {
            if (argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out)
            {
                var target = argument.Value is IDeclarationExpressionOperation declared
                    ? declared.Expression
                    : argument.Value;
                Assign(target, written, strong: argument.Parameter.RefKind == RefKind.Out, current, opaque, graph);
            }
        }
    }

    // M(&k): the callee may write through the address, which no summary follows, so what it writes is thread-variant
    // in every variable whose address the method takes
    private void WriteThroughAddress(IOperation call, ThreadVariance[] current)
    {
        var recorder = state.Recorder;
        if (!recorder.WritesThroughAddress(call))
        {
            return;
        }

        foreach (var symbol in recorder.AddressExposed)
        {
            if (recorder.TryGetValue(symbol, out var index))
            {
                current[index] |= ThreadVariance.Block;
            }
        }
    }

    private ThreadVariance EvaluateCreationOperands(ImmutableArray<IArgumentOperation> arguments, ControlFlowGraph graph,
        ThreadVariance[] current)
    {
        var variance = ThreadVariance.Uniform;
        foreach (var argument in arguments)
        {
            if (argument.Parameter?.RefKind != RefKind.Out)
            {
                variance |= state.Reader.Evaluate(argument.Value, graph, current);
            }
        }

        return variance;
    }

    // A write to a target: replaces the variance of the one variable it certainly writes, or adds to the variance of each
    // it may write (through a ref local, by ref, to a member of a struct, in a lambda or local function to a local
    // declared outside it). Which variables a target writes is the table of UniformityWriteTargets; a target it cannot
    // resolve adds to every variable whose address the method takes
    private void Assign(IOperation target, ThreadVariance variance, bool strong, ThreadVariance[] current,
        SyntaxNode? opaque, ControlFlowGraph graph, bool isRebind = false)
    {
        var recorder = state.Recorder;
        var written = recorder.GetWriteTarget(target, graph, isRebind);
        if (state.Reader.FollowsContexts)
        {
            foreach (var symbol in written.ContextUnresolved ? recorder.AddressExposed : written.ContextSymbols)
            {
                if (recorder.TryGetValue(symbol, out var index))
                {
                    current[index] |= variance;
                }
            }
        }

        // A member of a flow capture of a struct keeps the capture itself, which a read of the struct through the
        // capture sees
        if (target is IFieldReferenceOperation or IPropertyReferenceOperation &&
            UniformityWrites.GetStructRoot(target) is IFlowCaptureReferenceOperation capture)
        {
            AddToCaptureRoot(capture, variance, current);
        }

        foreach (var symbol in written.Symbols)
        {
            if (!recorder.TryGetValue(symbol, out var index))
            {
                continue;
            }

            if (strong && written.Strong && (opaque == null || IsDeclaredIn(symbol, opaque)))
            {
                current[index] = variance;
            }
            else
            {
                current[index] |= variance;
            }
        }

        if (!written.Unresolved)
        {
            return;
        }

        foreach (var symbol in recorder.AddressExposed)
        {
            if (recorder.TryGetValue(symbol, out var index))
            {
                current[index] |= variance;
            }
        }
    }
}
