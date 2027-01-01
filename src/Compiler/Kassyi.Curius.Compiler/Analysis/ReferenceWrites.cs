using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>A write that <see cref="ReferenceWrites"/> found.</summary>
/// <param name="Reference">
/// The reference to the variable, or to a local that refers to it, where the write starts.
/// </param>
/// <param name="Use">The last operation that stands for the variable; its parent writes it.</param>
internal readonly record struct ReferenceWrite(IOperation Reference, IOperation Use);

/// <summary>
/// Finds where a body writes a variable, following the reference to it through the locals that keep it (<c>ref</c>
/// locals, spans, pointers, <c>foreach (ref ...)</c> variables) and into the functions that take it.
/// </summary>
/// <remarks>
/// <para>
/// The forms are those of <see cref="VariableUses"/>. A function that takes the reference writes the variable when its
/// own body does, so passing it to one that only reads it is a read. A reference that a callee gives back without
/// writing through the one it took is followed as the variable itself: what the caller does with it decides. What
/// cannot be followed counts as a write: a form that the table does not list, a reference that is stored outside a
/// local, and a callee without a body whose record does not say that it writes nothing.
/// </para>
/// <para>
/// The locals are followed without regard to the order of the statements: a local that is given two variables is taken
/// to refer to both.
/// </para>
/// </remarks>
internal sealed class ReferenceWrites
{
    // By parameter, and by method for the receiver of a struct member
    private static readonly PerCompilationSymbolCache<ISymbol, bool> s_writes = new();

    private readonly Compilation _compilation;
    private readonly HashSet<ISymbol> _visited;
    private readonly Dictionary<ILocalSymbol, ImmutableArray<IOperation>.Builder> _locals =
        new(SymbolEqualityComparer.Default);

    /// <param name="body">The operations of the body, where the uses of its locals are looked for.</param>
    /// <param name="compilation">The compilation of the body.</param>
    public ReferenceWrites(IOperation body, Compilation compilation)
        : this(body, compilation, new HashSet<ISymbol>(SymbolEqualityComparer.Default))
    {
    }

    private ReferenceWrites(IOperation body, Compilation compilation, HashSet<ISymbol> visited)
    {
        _compilation = compilation;
        _visited = visited;
        foreach (var operation in body.DescendantsAndSelf())
        {
            if (operation is not ILocalReferenceOperation { Local: var local })
            {
                continue;
            }

            if (!_locals.TryGetValue(local, out var references))
            {
                references = ImmutableArray.CreateBuilder<IOperation>();
                _locals.Add(local, references);
            }

            references.Add(operation);
        }
    }

    /// <summary>
    /// What the use that starts at <paramref name="reference"/> does with the variable:
    /// <see cref="VariableUse.Read"/>, <see cref="VariableUse.Changed"/> or, when a local keeps the reference,
    /// <see cref="VariableUse.Stored"/>.
    /// </summary>
    /// <param name="reference">The operation that names the variable.</param>
    /// <param name="refersToVariable">
    /// Whether <paramref name="reference"/> is a span or a pointer whose value refers to the variable.
    /// </param>
    /// <param name="use">The last operation that stands for the variable.</param>
    public VariableUse Follow(IOperation reference, bool refersToVariable, out IOperation use)
    {
        var outcome = VariableUses.Follow(reference, WritesReceiver, out use, refersToVariable);
        while (use.Parent is { } made)
        {
            if (outcome == VariableUse.Sliced || (outcome == VariableUse.Taken && made is IAddressOfOperation))
            {
                outcome = VariableUses.Follow(made, WritesReceiver, out use, refersToVariable: true);
            }
            else if (outcome == VariableUse.Taken && GetCallGivingBack(use) is { } call)
            {
                // The reference that the call gives back may be the one it took: what is done with it decides
                outcome = VariableUses.Follow(call, WritesReceiver, out use,
                    refersToVariable: call.TargetMethod.RefKind == RefKind.None);
            }
            else if (outcome == VariableUse.Taken && made is ISimpleAssignmentOperation
                     {
                         IsRef: true, Target: ILocalReferenceOperation
                     } rebinding && rebinding.Value == use)
            {
                // F(ref (r = ref v)): when F only reads, what is done with r later decides
                if (Follow(rebinding, refersToVariable: false, out var last) == VariableUse.Read)
                {
                    return VariableUse.Stored;
                }

                use = last;
                return VariableUse.Changed;
            }
            else
            {
                break;
            }
        }

        return outcome switch
        {
            VariableUse.Read or VariableUse.TakenReadOnly => VariableUse.Read,
            VariableUse.Stored => VariableUse.Stored,
            VariableUse.Taken when !WritesTaken(use) => VariableUse.Read,
            _ => VariableUse.Changed
        };
    }

    /// <summary>
    /// Adds to <paramref name="into"/> the writes through the local that keeps the reference <paramref name="use"/>
    /// (<see cref="VariableUse.Stored"/>), and through the locals that take it from there.
    /// </summary>
    public void AddWritesOfStore(IOperation use, ImmutableArray<ReferenceWrite>.Builder into)
    {
        var followed = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        var pending = new Stack<IOperation>();
        pending.Push(use);
        while (pending.Count > 0)
        {
            var stored = pending.Pop();
            if (VariableUses.GetStore(stored) is not { } local)
            {
                into.Add(new ReferenceWrite(stored, stored));
                continue;
            }

            if (!followed.Add(local) || !_locals.TryGetValue(local, out var references))
            {
                continue;
            }

            foreach (var reference in references)
            {
                switch (Follow(reference, local.RefKind == RefKind.None, out var last))
                {
                    case VariableUse.Changed:
                        into.Add(new ReferenceWrite(reference, last));
                        break;
                    case VariableUse.Stored:
                        pending.Push(last);
                        break;
                }
            }
        }
    }

    // Whether the member or the callee that takes the reference writes through it
    private bool WritesTaken(IOperation use) => use.Parent switch
    {
        IArgumentOperation { Parameter: { } parameter, Parent: IInvocationOperation call } =>
            WritesArgument(call.TargetMethod, parameter),
        IInvocationOperation call when call.Instance == use => SpanWriteClassifier.IsWritableSpan(use.Type)
            ? SpanWriteClassifier.ClassifyMethod(call.TargetMethod) is not
                (SpanMemberKind.CopyTo or SpanMemberKind.TryCopyTo)
            : GivesReferenceBack(call.TargetMethod) || WritesReceiver(call.TargetMethod),
        _ => true
    };

    private static bool GivesReferenceBack(IMethodSymbol method) =>
        method.RefKind != RefKind.None || method.ReturnType is { IsRefLikeType: true } or IPointerTypeSymbol;

    // The call that takes the reference <use> as an argument or as the receiver, gives a reference back and does not
    // itself write through the one it took; null for any other use. A writable span as the receiver is classified by
    // its member instead (WritesTaken)
    private IInvocationOperation? GetCallGivingBack(IOperation use)
    {
        switch (use.Parent)
        {
            case IArgumentOperation { Parameter: { } parameter, Parent: IInvocationOperation call }
                when GivesReferenceBack(call.TargetMethod):
            {
                var definition = DeviceFunctionBodies.GetMethodWithBody(call.TargetMethod);
                return parameter.Ordinal < definition.Parameters.Length &&
                       !Writes(definition.Parameters[parameter.Ordinal], definition)
                    ? call
                    : null;
            }
            case IInvocationOperation call when call.Instance == use && !SpanWriteClassifier.IsWritableSpan(use.Type) &&
                                                GivesReferenceBack(call.TargetMethod):
                return WritesReceiver(call.TargetMethod) ? null : call;
            default:
                return null;
        }
    }

    private bool WritesArgument(IMethodSymbol method, IParameterSymbol parameter)
    {
        if (GivesReferenceBack(method))
        {
            return true;
        }

        var definition = DeviceFunctionBodies.GetMethodWithBody(method);
        return parameter.Ordinal >= definition.Parameters.Length ||
               Writes(definition.Parameters[parameter.Ordinal], definition);
    }

    private bool WritesReceiver(IMethodSymbol method)
    {
        var definition = DeviceFunctionBodies.GetMethodWithBody(method);
        return Writes(definition, definition);
    }

    // [WHY] The question is whether a write can be reached, so a function met before in the same walk adds nothing: its
    // writes ended the walk, or it had none. A walk that ends without one settles every function it met
    private bool Writes(ISymbol variable, IMethodSymbol method)
    {
        var cache = s_writes.For(_compilation);
        if (cache.TryGetValue(variable, out var known))
        {
            return known;
        }

        var isFirst = _visited.Count == 0;
        if (!_visited.Add(variable))
        {
            return false;
        }

        var writes = ScanBodies(variable, method);
        if (writes)
        {
            cache[variable] = true;
        }
        else if (isFirst)
        {
            foreach (var visited in _visited)
            {
                cache.TryAdd(visited, false);
            }
        }

        if (isFirst)
        {
            _visited.Clear();
        }

        return writes;
    }

    private bool ScanBodies(ISymbol variable, IMethodSymbol method)
    {
        if (DeviceFunctionBodies.NamesOtherParameters(method))
        {
            return true;
        }

        if (!DeviceFunctionBodies.TryGet(method, _compilation, out var bodies))
        {
            var effect = DeviceFunctionEffects.Classify(method, _compilation);
            return effect.WritesMemory() ||
                   (effect.Writes() && (variable is not IParameterSymbol parameter || WritesParameter(parameter, method)));
        }

        foreach (var body in bodies)
        {
            var syntax = body is ArrowExpressionClauseSyntax arrow ? arrow.Expression : body;
            if (_compilation.GetCachedSemanticModel(syntax.SyntaxTree).GetOperation(syntax) is not { } root ||
                new ReferenceWrites(root, _compilation, _visited).WritesIn(root, variable))
            {
                return true;
            }
        }

        return false;
    }

    // Of a method without a body that writes only through its parameters. The record of a device function counts a
    // write through a span or a pointer as one of memory. The declaration of any other method
    // (int.TryFormat(span, out n)) tells nothing about what it writes there
    private bool WritesParameter(IParameterSymbol parameter, IMethodSymbol method) =>
        parameter.RefKind is RefKind.Ref or RefKind.Out ||
        ((SpanWriteClassifier.IsWritableSpan(parameter.Type) || parameter.Type is IPointerTypeSymbol) &&
         !DeviceExportTable.TryFindFunction(method, _compilation, out _));

    private bool WritesIn(IOperation root, ISymbol variable)
    {
        var writes = ImmutableArray.CreateBuilder<ReferenceWrite>();
        foreach (var operation in root.DescendantsAndSelf())
        {
            if (!IsReferenceTo(operation, variable))
            {
                continue;
            }

            switch (Follow(operation, variable is IParameterSymbol { RefKind: RefKind.None }, out var use))
            {
                case VariableUse.Changed:
                    return true;
                case VariableUse.Stored:
                    AddWritesOfStore(use, writes);
                    break;
            }
        }

        return writes.Count > 0;
    }

    /// <summary>
    /// Whether the operation names the variable: a parameter, or the struct that a method runs on, for which the method
    /// itself stands.
    /// </summary>
    /// <remarks>
    /// A member names a field of its struct also by the parameter of the primary constructor that the field holds
    /// (<c>struct Counter(int n) { void Add(int by) =&gt; n += by; }</c>).
    /// </remarks>
    internal static bool IsReferenceTo(IOperation operation, ISymbol variable) => operation switch
    {
        IParameterReferenceOperation reference =>
            SymbolEqualityComparer.Default.Equals(reference.Parameter, variable) ||
            (variable is IMethodSymbol && reference.Parameter.ContainingSymbol is IMethodSymbol constructor &&
             !SymbolEqualityComparer.Default.Equals(constructor, variable) && constructor.IsPrimaryConstructor()),
        IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } =>
            variable is IMethodSymbol,
        _ => false
    };
}
