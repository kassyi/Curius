using Kassyi.Curius.Compiler.Layout;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the parts of a struct variable to which a function gives away a reference or a pointer, so that code which does
/// not name the variable may change them later, for <see cref="UnkeptArguments"/>.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] The type of a value does not tell whether it refers to the variable: a <c>long</c> can carry an address. So the
/// question is asked where the reference is made. A part that no operation of the function gives away is reached only by
/// its name, or by a <c>ref</c> local of <see cref="Aliases"/>.
/// </para>
/// <para>
/// The walk follows a reference into the functions that take it and through the <c>ref</c> locals that keep it, without
/// regard to the order of the statements (a loop may run them again). <see cref="VariableUses"/> lists the uses that only
/// read or write the variable; any use that it does not list, and a function whose body the compilation does not have,
/// gives the reference away.
/// </para>
/// </remarks>
internal sealed class ReferenceEscapes
{
    private enum Flow
    {
        /// <summary>The use keeps no reference that the walk has not followed or recorded.</summary>
        Ends,

        /// <summary>The function returns the reference to its caller, which goes on with it.</summary>
        GivenBack
    }

    private readonly Compilation _compilation;
    private readonly ImmutableArray<FieldPath>.Builder _parts = ImmutableArray.CreateBuilder<FieldPath>();
    private readonly Dictionary<ILocalSymbol, ImmutableArray<FieldPath>> _aliases = new(SymbolEqualityComparer.Default);

    // By variable (a parameter, a ref local, or the method for the struct that it runs on) and part. [WHY] A walk that
    // meets itself adds nothing to its own answer
    private readonly Dictionary<ISymbol, Dictionary<string, Flow>> _flows = new(SymbolEqualityComparer.Default);

    private ReferenceEscapes(Compilation compilation)
    {
        _compilation = compilation;
    }

    /// <summary>The parts that something out of sight may change.</summary>
    public ImmutableArray<FieldPath> Parts => _parts.ToImmutable();

    /// <summary>The <c>ref</c> locals that may refer to a part of the variable, with these parts.</summary>
    public IReadOnlyDictionary<ILocalSymbol, ImmutableArray<FieldPath>> Aliases => _aliases;

    /// <summary>The references that <paramref name="method"/> makes to its <paramref name="variable"/>.</summary>
    public static ReferenceEscapes Find(IMethodSymbol method, IParameterSymbol variable, Compilation compilation)
    {
        var escapes = new ReferenceEscapes(compilation);
        escapes.FlowIn(method, variable, FieldPath.Root);
        return escapes;
    }

    // Of a parameter of the method, or of the struct that it runs on when there is none
    private Flow FlowIn(IMethodSymbol method, IParameterSymbol? parameter, FieldPath path)
    {
        var definition = DeviceFunctionBodies.GetMethodWithBody(method);
        ISymbol variable = parameter is null ? definition : definition.Parameters[parameter.Ordinal];
        return Visit(variable, path, () => ScanBodies(definition, variable, path));
    }

    private Flow Visit(ISymbol variable, FieldPath path, Func<Flow> walk)
    {
        if (!_flows.TryGetValue(variable, out var flows))
        {
            flows = new Dictionary<string, Flow>(StringComparer.Ordinal);
            _flows.Add(variable, flows);
        }

        if (flows.TryGetValue(path.Key, out var known))
        {
            return known;
        }

        flows[path.Key] = Flow.Ends;
        return flows[path.Key] = walk();
    }

    private Flow Escape(FieldPath path)
    {
        _parts.Add(path);
        return Flow.Ends;
    }

    private Flow ScanBodies(IMethodSymbol definition, ISymbol variable, FieldPath path)
    {
        if (!DeviceFunctionBodies.TryGetOperations(definition, _compilation, out var roots))
        {
            return HasNoWayOut(definition, variable) ? Flow.Ends : Escape(path);
        }

        var result = Flow.Ends;
        foreach (var root in roots)
        {
            foreach (var operation in root.DescendantsAndSelf())
            {
                if (!ReferenceWrites.IsReferenceTo(operation, variable))
                {
                    continue;
                }

                var part = operation is IParameterReferenceOperation { Parameter: var captured } &&
                           variable is IMethodSymbol
                    ? path.AddCaptured(definition.ContainingType, captured)
                    : path;
                if (Follow(operation, part, root, definition) == Flow.GivenBack)
                {
                    result = Flow.GivenBack;
                }
            }
        }

        return result;
    }

    // Whether a function without a body in the compilation has nothing to put a reference to <taken> into
    private bool HasNoWayOut(IMethodSymbol method, ISymbol taken)
    {
        if (method.ContainingType is { Name: "Interlocked" or "Volatile", ContainingType: null } type &&
            type.ContainingNamespace.IsSystemThreading())
        {
            return true;
        }

        // A constructor and an instance method can also store it in their struct (new Span<int>(ref x))
        return method.RefKind == RefKind.None && (method.ReturnsVoid || HoldsNoAddress(method.ReturnType)) &&
               (method.IsStatic || taken is IMethodSymbol || HoldsNoAddress(method.ContainingType)) &&
               (method.ContainingType.SpecialType != SpecialType.None ||
                DeviceFunctionEffects.Classify(method, _compilation) != DeviceFunctionEffect.Memory) &&
               method.Parameters
                   .AsStackEnumerable()
                   .All(taken, static (parameter, reference) =>
                       SymbolEqualityComparer.Default.Equals(parameter, reference) ||
                       (parameter.RefKind == RefKind.None && HoldsNoAddress(parameter.Type)));
    }

    // A number, or a struct made only of numbers
    private static bool HoldsNoAddress(ITypeSymbol type)
    {
        using var visits = StructVisits.Start();
        return HoldsNoAddress(type, visits);
    }

    // [WHY] Each struct is searched once (visits), also one that holds itself (CS0523)
    private static bool HoldsNoAddress(ITypeSymbol type, StructVisits visits)
    {
        if (type is { TypeKind: TypeKind.Enum } or
            {
                IsValueType: true,
                SpecialType: not (SpecialType.None or SpecialType.System_IntPtr or SpecialType.System_UIntPtr)
            })
        {
            return true;
        }

        if (type is not INamedTypeSymbol { IsUnmanagedType: true, SpecialType: SpecialType.None })
        {
            return false;
        }

        if (!visits.TryVisit(type))
        {
            return true;
        }

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field && !HoldsNoAddress(field.Type, visits))
            {
                return false;
            }
        }

        return true;
    }

    // What becomes of the reference to the part at <path> that <use> stands for
    private Flow Follow(IOperation use, FieldPath path, IOperation root, IMethodSymbol method)
    {
        while (use.Parent is { } parent)
        {
            // A fixed-size buffer and the span made of an inline array refer to the variable by their value. The value of
            // any other object, pointer or span refers to something that is not a part of the variable
            var refersByValue = use is IFieldReferenceOperation { Field.IsFixedSizeBuffer: true } ||
                                (use is IConversionOperation or IInlineArrayAccessOperation &&
                                 SpanWriteClassifier.IsWritableSpan(use.Type));
            if (!refersByValue)
            {
                var refersElsewhere = use.Type is { IsReferenceType: true } or IPointerTypeSymbol ||
                                      use.Type?.IsSpanOrReadOnlySpan() == true;
                Flow? flow = parent switch
                {
                    IReturnOperation => FollowReturn(use, path, method),
                    IArgumentOperation { Parameter: { } parameter } => FollowArgument(parameter, path),
                    IInvocationOperation invocation when invocation.Instance == use =>
                        refersElsewhere ? Flow.Ends : FlowOfReceiver(invocation.TargetMethod, path),
                    IPropertyReferenceOperation property when property.Instance == use =>
                        refersElsewhere ? Flow.Ends : FlowOfAccessors(property.Property, path),
                    ISimpleAssignmentOperation { IsRef: true } rebinding when rebinding.Value == use =>
                        FollowStore(use, path, root, method),
                    IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol: var local } }
                        when local.IsRef || refersElsewhere =>
                        local.IsRef ? FollowStore(use, path, root, method) : Flow.Ends,
                    IBinaryOperation { OperatorMethod: { } called } when !TakesValues(called) => Escape(path),
                    IUnaryOperation { OperatorMethod: { } called } when !TakesValues(called) => Escape(path),
                    IConversionOperation { OperatorMethod: { } called } when !TakesValues(called) => Escape(path),
                    _ => null
                };
                if (flow is { } known)
                {
                    if (known == Flow.Ends || parent is IReturnOperation or ISimpleAssignmentOperation
                            or IVariableInitializerOperation)
                    {
                        return known;
                    }

                    // The call gives the reference back
                    use = parent is IArgumentOperation { Parent: { } call } ? call : parent;
                    continue;
                }
            }

            switch (VariableUses.Classify(use, static _ => true))
            {
                case VariableUse.PassedOn:
                    path = !refersByValue && parent is IFieldReferenceOperation field ? path.Add(field.Field) : path;
                    use = parent;
                    continue;
                case VariableUse.Read or VariableUse.Changed:
                    return Flow.Ends;
                case VariableUse.Stored:
                    return FollowStore(use, path, root, method);
                default:
                    return Escape(path);
            }
        }

        // The body of an expression-bodied member
        return FollowReturn(use, path, method);
    }

    private Flow FollowArgument(IParameterSymbol parameter, FieldPath path) => parameter switch
    {
        { RefKind: RefKind.None } => Flow.Ends,
        { ContainingSymbol: IMethodSymbol callee } => FlowIn(callee, parameter, path),
        _ => Escape(path)
    };

    private Flow FollowStore(IOperation use, FieldPath path, IOperation root, IMethodSymbol method)
    {
        if (VariableUses.GetStore(use) is not { IsRef: true } local)
        {
            return Escape(path);
        }

        return Visit(local, path, () =>
        {
            _aliases[local] = _aliases.TryGetValue(local, out var parts)
                ? parts.Add(path)
                : ImmutableArray.Create(path);
            var result = Flow.Ends;
            foreach (var operation in root.DescendantsAndSelf())
            {
                if (operation is ILocalReferenceOperation reference &&
                    SymbolEqualityComparer.Default.Equals(reference.Local, local) &&
                    Follow(reference, path, root, method) == Flow.GivenBack)
                {
                    result = Flow.GivenBack;
                }
            }

            return result;
        });
    }

    // A lambda or a local function that returns a reference gives it to a caller that the walk does not look for
    private Flow FollowReturn(IOperation use, FieldPath path, IMethodSymbol method)
    {
        for (var parent = use.Parent; parent is not null; parent = parent.Parent)
        {
            var function = parent switch
            {
                IAnonymousFunctionOperation lambda => lambda.Symbol,
                ILocalFunctionOperation local => local.Symbol,
                _ => null
            };
            if (function is not null && !SymbolEqualityComparer.Default.Equals(function, method))
            {
                return function.RefKind == RefKind.None ? Flow.Ends : Escape(path);
            }
        }

        return method.RefKind == RefKind.None ? Flow.Ends : Flow.GivenBack;
    }

    // The body of a member that an interface or an extension block supplies is not looked up
    private Flow FlowOfReceiver(IMethodSymbol member, FieldPath path) =>
        member.ContainingType is { IsValueType: true, IsExtension: false }
            ? FlowIn(member, parameter: null, path)
            : Escape(path);

    private Flow FlowOfAccessors(IPropertySymbol property, FieldPath path)
    {
        if (StructAbiMembers.IsAutoProperty(property))
        {
            return Flow.Ends;
        }

        if (property.SetMethod is { } setter)
        {
            FlowOfReceiver(setter, path);
        }

        return property.GetMethod is { } getter ? FlowOfReceiver(getter, path) : Flow.Ends;
    }

    private static bool TakesValues(IMethodSymbol method) => method.Parameters
        .AsStackEnumerable()
        .All(static parameter => parameter.RefKind == RefKind.None);
}
