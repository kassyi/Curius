using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The calls of a <see cref="SplicedFlowGraph"/> that may run a lambda or local function through a delegate, and the
/// bodies each may run.
/// </summary>
/// <remarks>
/// <para>
/// The graph has a lambda where it is created and a local function where it is converted to a delegate, so the data flow
/// sees what the body writes and returns there only. The body runs where the delegate is called:
/// <c>Action set = () =&gt; k = ThreadIndex.X; k = n; set();</c> leaves <c>k</c> thread-variant, and
/// <c>Func&lt;int, bool&gt; above = x =&gt; x &gt; k; k = ThreadIndex.X;</c> makes the result of <c>above</c>
/// thread-variant. <see cref="UniformityDelegateReplay"/> runs the bodies again at each of these calls.
/// </para>
/// <para>
/// A call counts when it invokes a delegate, or when its receiver, an argument or the value a setter stores has a type
/// that can hold one. The body of a delegate that <see cref="TryResolve"/> cannot follow may be any body of the method
/// that becomes a delegate.
/// </para>
/// </remarks>
/// <param name="nodes">The recorded nodes of the graph.</param>
/// <param name="values">The value indices of the graph.</param>
internal sealed class UniformityDelegateCalls(ImmutableArray<UniformityNode>.Builder nodes, UniformityValues values)
{
    // A struct nested deeper than this is taken to hold a delegate; it ends a struct that contains itself through a
    // generic argument
    private const int MaxTypeDepth = 8;

    private readonly ImmutableArray<UniformityBodyRange>.Builder _bodies =
        ImmutableArray.CreateBuilder<UniformityBodyRange>();

    private readonly HashSet<SyntaxNode> _spliced = new();

    // The first node of each body being built, innermost last
    private readonly Stack<int> _starts = new();

    private readonly ImmutableArray<(IOperation Call, int Node)>.Builder _calls =
        ImmutableArray.CreateBuilder<(IOperation Call, int Node)>();

    // By node as well: the graph of a local function is the same object in each of its splices, so a call in it is the
    // same operation at another node
    private readonly HashSet<(IOperation Call, int Node)> _recorded = new();

    private readonly Dictionary<IOperation, UniformityDelegateCall> _resolved = new();

    /// <summary>A body starts at the next node.</summary>
    public void OnBodyEntered() => _starts.Push(nodes.Count);

    /// <summary>The innermost body ended at the node before the last one, which follows the body.</summary>
    public void OnBodyExited(SplicedBody body)
    {
        var first = _starts.Pop();
        if (body.IsOpaque)
        {
            _bodies.Add(new UniformityBodyRange(body, first, nodes.Count - 2));
            _spliced.Add(body.Syntax);
        }
    }

    /// <summary>
    /// Records <paramref name="operation"/> at <paramref name="node"/> when it may run a body through a delegate.
    /// </summary>
    public void Add(IOperation operation, ControlFlowGraph graph, SyntaxNode? opaque, int node)
    {
        if (!MayRunDelegate(operation) || !_recorded.Add((operation, node)))
        {
            return;
        }

        _calls.Add((operation, node));
        nodes[node].Events.Add(new UniformityEvent(UniformityEventKind.DelegateCall, operation, graph, opaque));
    }

    /// <summary>
    /// Records the accessors and operators in <paramref name="operation"/> that may run a body through a delegate; a call
    /// and an object creation are recorded where they return.
    /// </summary>
    public void AddNested(IOperation operation, ControlFlowGraph graph, SyntaxNode? opaque, int node)
    {
        foreach (var descendant in operation.DescendantsAndSelf())
        {
            if (descendant is not (IInvocationOperation or IObjectCreationOperation))
            {
                Add(descendant, graph, opaque, node);
            }
        }
    }

    /// <summary>
    /// The locals and parameters declared outside the local function <paramref name="function"/> that its splice around
    /// <paramref name="node"/> writes; called after <see cref="Complete"/>, which adds what delegates write.
    /// </summary>
    public HashSet<int> GetOuterWrites(SyntaxNode function, int node)
    {
        var bodies = new List<UniformityBodyRange>();
        foreach (var range in _bodies)
        {
            if (range.Body.Syntax == function && range.Contains(node))
            {
                bodies.Add(range);
            }
        }

        return GetOuterWrites(bodies, values.GetSymbols());
    }

    /// <summary>What the recorded call <paramref name="operation"/> may run; false when it runs no body of the graph.</summary>
    public bool TryGet(IOperation operation, [NotNullWhen(true)] out UniformityDelegateCall? call) =>
        _resolved.TryGetValue(operation, out call);

    /// <summary>
    /// Resolves every recorded call, once the writes of the graph are resolved, and marks what its bodies write as
    /// written at its node.
    /// </summary>
    public void Complete(SemanticModel model)
    {
        if (_bodies.Count == 0)
        {
            return;
        }

        var direct = new List<UniformityBodyRange>[_calls.Count];
        for (var i = 0; i < direct.Length; i++)
        {
            direct[i] = GetBodies(_calls[i].Call, model);
        }

        // The closures first: marking a value written at a node must not reach the closure of another call
        var symbols = values.GetSymbols();
        var outer = ImmutableArray.CreateBuilder<(int Node, int Value)>();
        for (var i = 0; i < direct.Length; i++)
        {
            if (direct[i].Count == 0)
            {
                continue;
            }

            var bodies = Close(direct[i], direct);
            var writes = ImmutableArray.CreateBuilder<int>();
            foreach (var value in GetOuterWrites(bodies, symbols))
            {
                writes.Add(value);
                outer.Add((_calls[i].Node, value));
            }

            var returned = ImmutableArray.CreateBuilder<int>();
            AddResults(bodies, returned);
            var results = ImmutableArray.CreateBuilder<int>();
            AddResults(direct[i], results);
            _resolved[_calls[i].Call] = new UniformityDelegateCall(bodies.ToImmutableArray(), writes.ToImmutable(),
                returned.ToImmutable(), results.ToImmutable(), GetCarriers(_calls[i].Call));
        }

        foreach (var (node, value) in outer)
        {
            UniformityWrites.AddWritten(nodes[node], value);
        }
    }

    // The bodies that the delegates of the call may refer to, every body that becomes a delegate when one is not followed
    private List<UniformityBodyRange> GetBodies(IOperation call, SemanticModel model)
    {
        var targets = new HashSet<SyntaxNode>();
        var isResolved = true;
        foreach (var operand in GetOperands(call))
        {
            isResolved = isResolved && (!MayHoldDelegate(operand.Type, 0) || TryResolve(operand, model, targets));
        }

        // A recursive local function is not spliced again, so a target may have no nodes
        isResolved = isResolved && targets.IsSubsetOf(_spliced);
        var bodies = new List<UniformityBodyRange>();
        foreach (var range in _bodies)
        {
            if (isResolved ? targets.Contains(range.Body.Syntax) : range.Body.Kind != SplicedBodyKind.LocalFunctionCall)
            {
                bodies.Add(range);
            }
        }

        return bodies;
    }

    // direct, and the bodies of every call through a delegate that those make
    private List<UniformityBodyRange> Close(List<UniformityBodyRange> direct, List<UniformityBodyRange>[] ofCall)
    {
        var closure = new List<UniformityBodyRange>(direct);
        for (var next = 0; next < closure.Count; next++)
        {
            for (var i = 0; i < ofCall.Length; i++)
            {
                if (!closure[next].Contains(_calls[i].Node))
                {
                    continue;
                }

                foreach (var body in ofCall[i])
                {
                    if (!closure.Contains(body))
                    {
                        closure.Add(body);
                    }
                }
            }
        }

        return closure;
    }

    // The locals and parameters written in the bodies and declared outside all of them
    private HashSet<int> GetOuterWrites(List<UniformityBodyRange> bodies, Dictionary<int, ISymbol> symbols)
    {
        var written = new HashSet<int>();
        foreach (var body in bodies)
        {
            for (var node = body.First; node <= body.Last; node++)
            {
                AddOuter(nodes[node].Written, bodies, symbols, written);
                AddOuter(nodes[node].ContextWritten, bodies, symbols, written);
            }
        }

        return written;
    }

    private static void AddOuter(ImmutableArray<int>.Builder values, List<UniformityBodyRange> bodies,
        Dictionary<int, ISymbol> symbols, HashSet<int> written)
    {
        foreach (var value in values)
        {
            if (symbols.TryGetValue(value, out var symbol) && !IsDeclaredInAny(symbol, bodies))
            {
                written.Add(value);
            }
        }
    }

    private static bool IsDeclaredInAny(ISymbol symbol, List<UniformityBodyRange> bodies)
    {
        foreach (var body in bodies)
        {
            if (UniformitySolver.IsDeclaredIn(symbol, body.Body.Syntax))
            {
                return true;
            }
        }

        return false;
    }

    private void AddResults(List<UniformityBodyRange> bodies, ImmutableArray<int>.Builder results)
    {
        foreach (var body in bodies)
        {
            if (values.TryGetResult(body.Body.Syntax, out var result) && !results.Contains(result))
            {
                results.Add(result);
            }
        }
    }

    // The variables in the call that can hold a delegate
    private ImmutableArray<int> GetCarriers(IOperation call)
    {
        var carriers = ImmutableArray.CreateBuilder<int>();
        foreach (var operand in GetOperands(call))
        {
            foreach (var operation in operand.DescendantsAndSelf())
            {
                var symbol = operation switch
                {
                    ILocalReferenceOperation local => local.Local,
                    IParameterReferenceOperation parameter => parameter.Parameter,
                    _ => (ISymbol?)null
                };
                if (symbol != null && MayHoldDelegate(operation.Type, 0) &&
                    values.TryGetValue(symbol, out var index) && !carriers.Contains(index))
                {
                    carriers.Add(index);
                }
            }
        }

        return carriers.ToImmutable();
    }

    // The bodies that value may refer to, into targets; false for a value that is not followed
    private static bool TryResolve(IOperation value, SemanticModel model, HashSet<SyntaxNode> targets)
    {
        switch (value)
        {
            case { ConstantValue.HasValue: true } or IDefaultValueOperation:
                return true;
            case IAnonymousFunctionOperation lambda:
                targets.Add(lambda.Syntax);
                return true;
            case IFlowAnonymousFunctionOperation lambda:
                targets.Add(lambda.Syntax);
                return true;
            case IDelegateCreationOperation creation:
                return TryResolve(creation.Target, model, targets);
            case IConversionOperation { OperatorMethod: null } conversion:
                return TryResolve(conversion.Operand, model, targets);
            case IMethodReferenceOperation { Method.MethodKind: MethodKind.LocalFunction }:
                if (DelegateCarrierScanner.GetDelegateBody(value) is not { } localFunction)
                {
                    return false;
                }

                targets.Add(localFunction);
                return true;
            case IMethodReferenceOperation method:
                // Another method cannot name the locals of this one, unless its receiver holds a delegate
                return !MayHoldDelegate(method.Instance?.Type, 0);
            case IInvocationOperation invocation when StackLinqSymbols.IsStackLinqMethod(invocation.TargetMethod):
                foreach (var operand in GetOperands(invocation))
                {
                    if (MayHoldDelegate(operand.Type, 0) && !TryResolve(operand, model, targets))
                    {
                        return false;
                    }
                }

                return true;
            case ILocalReferenceOperation { Local: { IsRef: false } local }
                when local.TryGetDeclaringSyntax<VariableDeclaratorSyntax>(out var declarator) &&
                     declarator.Initializer?.Value is { } initializer &&
                     declarator.SyntaxTree == model.SyntaxTree &&
                     !VariableWrites.IsWritten(local, model.Compilation):
                // An initializer without an operation of its own (one in parentheses) is not followed
                return model.GetOperation(initializer) is { } initial && TryResolve(initial, model, targets);
            default:
                return false;
        }
    }

    private static bool MayRunDelegate(IOperation operation)
    {
        switch (operation)
        {
            // An operator of StackLinq that returns a query only stores its lambda, which runs when the query is read
            case IInvocationOperation invocation when StackLinqSymbols.IsStackLinqMethod(invocation.TargetMethod) &&
                                                      StackLinqSymbols.IsStackLinqType(invocation.Type):
                return false;
            case IInvocationOperation { TargetMethod.MethodKind: MethodKind.DelegateInvoke }:
                return true;
        }

        foreach (var operand in GetOperands(operation))
        {
            if (MayHoldDelegate(operand.Type, 0))
            {
                return true;
            }
        }

        return false;
    }

    // The receiver and arguments of what runs code of a method: a call, a constructor, an accessor, a user-defined
    // operator; none for any other operation
    private static ImmutableArray<IOperation> GetOperands(IOperation operation)
    {
        switch (operation)
        {
            case IInvocationOperation invocation:
                return GetOperands(invocation.Instance, invocation.Arguments);
            case IObjectCreationOperation creation:
                return GetOperands(null, creation.Arguments);
            case IPropertyReferenceOperation property:
                return GetPropertyOperands(property);
            case IBinaryOperation { OperatorMethod: not null }:
            case IUnaryOperation { OperatorMethod: not null }:
            case IConversionOperation { OperatorMethod: not null }:
            case IIncrementOrDecrementOperation { OperatorMethod: not null }:
            case ICompoundAssignmentOperation { OperatorMethod: not null }:
                return operation.ChildOperations.ToImmutableArray();
            default:
                return ImmutableArray<IOperation>.Empty;
        }
    }

    // A setter also takes the value: the assigned one, or, for a write that has no single value (a deconstruction, a
    // compound assignment, a target captured before its value), the property itself, which no body is followed from
    private static ImmutableArray<IOperation> GetPropertyOperands(IPropertyReferenceOperation property)
    {
        var operands = GetOperands(property.Instance, property.Arguments);
        return property.Parent switch
        {
            ISimpleAssignmentOperation assignment when assignment.Target == property => operands.Add(assignment.Value),
            ICompoundAssignmentOperation or ITupleOperation or IFlowCaptureOperation => operands.Add(property),
            _ => operands
        };
    }

    private static ImmutableArray<IOperation> GetOperands(IOperation? instance,
        ImmutableArray<IArgumentOperation> arguments)
    {
        var operands = ImmutableArray.CreateBuilder<IOperation>(arguments.Length + 1);
        if (instance != null)
        {
            operands.Add(instance);
        }

        foreach (var argument in arguments)
        {
            operands.Add(argument.Value);
        }

        return operands.ToImmutable();
    }

    // A delegate, a StackLinq query, an array of those, and a struct or tuple with a field of those types
    private static bool MayHoldDelegate(ITypeSymbol? type, int depth)
    {
        if (type == null)
        {
            return false;
        }

        if (type.TypeKind == TypeKind.Delegate || StackLinqSymbols.IsStackLinqType(type) || depth > MaxTypeDepth)
        {
            return true;
        }

        if (type is IArrayTypeSymbol array)
        {
            return MayHoldDelegate(array.ElementType, depth + 1);
        }

        if (type is not { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None })
        {
            return false;
        }

        // Span<Action>: the fields of a struct from metadata do not show what its type arguments are for
        if (type is INamedTypeSymbol { IsGenericType: true, IsTupleType: false } generic)
        {
            foreach (var argument in generic.TypeArguments)
            {
                if (MayHoldDelegate(argument, depth + 1))
                {
                    return true;
                }
            }
        }

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field && MayHoldDelegate(field.Type, depth + 1))
            {
                return true;
            }
        }

        return false;
    }
}
