using Kassyi.Curius.Compiler.Layout;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Whether a function may change a part of a ref struct variable that the frame does not keep, for
/// <see cref="KeptParameters"/>: a reference inside it (a span field), or a field that every resume passes again. A
/// change of a part that the frame keeps (<c>cursor.Position++</c>), also in a function that takes the variable by
/// reference or in one of its own members, is kept.
/// </summary>
/// <remarks>
/// The walk knows the fields from the variable down to each use, also inside a callee that gets a part by reference or
/// runs on it. The uses that leave a part that the frame does not keep as it was are listed; any other use, and a
/// function whose body the compilation does not have, counts as a change.
/// </remarks>
internal sealed class ReferencePartChanges
{
    private readonly Compilation _compilation;
    private readonly ImmutableArray<ImmutableArray<StructAbiMember>> _kept;

    // [WHY] A function met before in the same walk, for the same part, adds nothing: its change ended the walk, or it
    // had none
    private readonly Dictionary<ISymbol, HashSet<string>> _visited = new(SymbolEqualityComparer.Default);

    private ReferencePartChanges(Compilation compilation, ImmutableArray<ImmutableArray<StructAbiMember>> kept)
    {
        _compilation = compilation;
        _kept = kept;
    }

    /// <summary>
    /// Whether <paramref name="method"/> may change a part of its <paramref name="parameter"/> other than the
    /// <paramref name="kept"/> ones (<see cref="KeptParameter.Values"/>).
    /// </summary>
    public static bool MayChange(IParameterSymbol parameter, IMethodSymbol method,
        ImmutableArray<ImmutableArray<StructAbiMember>> kept, Compilation compilation) =>
        new ReferencePartChanges(compilation, kept).ChangesIn(method, parameter, FieldPath.Root);

    // Of a parameter of the method, or of the struct that the method runs on when there is none, which is the part at
    // the path of the variable
    private bool ChangesIn(IMethodSymbol method, IParameterSymbol? parameter, FieldPath path)
    {
        var definition = DeviceFunctionBodies.GetMethodWithBody(method);
        ISymbol variable = parameter is null ? definition : definition.Parameters[parameter.Ordinal];
        if (!Visit(variable, path))
        {
            return false;
        }

        if (!DeviceFunctionBodies.TryGetOperations(definition, _compilation, out var roots))
        {
            return true;
        }

        foreach (var root in roots)
        {
            var writes = new ReferenceWrites(root, _compilation);
            foreach (var operation in root.DescendantsAndSelf())
            {
                if (!ReferenceWrites.IsReferenceTo(operation, variable))
                {
                    continue;
                }

                // A member names a field of its struct also by the parameter of the primary constructor: the hidden
                // field that Roslyn declares for it
                var start = operation is IParameterReferenceOperation { Parameter: var captured } && parameter is null
                    ? CapturedFieldPath(definition.ContainingType, captured, path)
                    : path;
                if (MayChange(writes, operation, start, definition.ReturnsByRef || definition.ReturnsByRefReadonly))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // <path> and the field that stores <captured>, a parameter of the primary constructor of <type>; unknown when no
    // field of <type> stores it
    private static FieldPath CapturedFieldPath(INamedTypeSymbol type, IParameterSymbol captured, FieldPath path)
    {
        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol field &&
                StructAbiMembers.TryGetCapturedParameterName(field, out var name) &&
                name == captured.Name)
            {
                return path.Add(field);
            }
        }

        return FieldPath.Unknown;
    }

    private bool Visit(ISymbol variable, FieldPath path)
    {
        if (!_visited.TryGetValue(variable, out var paths))
        {
            paths = new HashSet<string>(StringComparer.Ordinal);
            _visited.Add(variable, paths);
        }

        return paths.Add(path.Key);
    }

    private bool MayChange(ReferenceWrites writes, IOperation reference, FieldPath path, bool returnsByRef)
    {
        var use = reference;
        while (true)
        {
            // What is written below a part that the frame keeps is kept; a value that it passes again must only be read
            if (use.Type is { } type && !KeptParameters.HoldsReference(type))
            {
                return !IsKept(path) && Writes(writes, use);
            }

            switch (use.Parent)
            {
                // What is written through an array or another object is not a part of the variable
                case IArrayElementReferenceOperation or IBinaryOperation when use.Type is { IsReferenceType: true }:
                case IMemberReferenceOperation or IInvocationOperation when use.Type is { IsReferenceType: true }:
                    return false;
                case IFieldReferenceOperation field when field.Instance == use && field.Field.RefKind == RefKind.None:
                    path = path.Add(field.Field);
                    use = field;
                    continue;
                // A ref field changes only when it is made to refer elsewhere: what is written through it is not a
                // part of the variable
                case IFieldReferenceOperation field when field.Instance == use:
                    return field.Parent is ISimpleAssignmentOperation { IsRef: true } rebinding &&
                           rebinding.Target == field;
                case IParenthesizedOperation or IConditionalOperation { IsRef: true }:
                    use = use.Parent;
                    continue;
                case IAssignmentOperation assignment:
                    return assignment.Target == use || assignment is ISimpleAssignmentOperation { IsRef: true };
                case IArgumentOperation { Parameter: { } parameter }:
                    return parameter.RefKind is RefKind.Ref or RefKind.Out &&
                           (parameter.ContainingSymbol is not IMethodSymbol callee ||
                            ChangesIn(callee, parameter, path));
                case IInvocationOperation invocation when invocation.Instance == use:
                    return ChangesReceiver(invocation.TargetMethod, path);
                case IPropertyReferenceOperation property when property.Instance == use:
                    return ChangesThrough(property, path);
                case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.IsRef: false } }:
                case IForEachLoopOperation:
                case IConversionOperation:
                // Uses that read the value
                case IBinaryOperation or IUnaryOperation or IIsPatternOperation or IInterpolationOperation:
                case IConditionalOperation conditional when conditional.Condition == use:
                case IReturnOperation when !returnsByRef && !IsInsideFunction(use):
                    return false;
                default:
                    return true;
            }
        }
    }

    // Whether the use writes the value, also through a local that keeps a reference to it
    private static bool Writes(ReferenceWrites writes, IOperation use)
    {
        var outcome = writes.Follow(use, refersToVariable: false, out var end);
        if (outcome == VariableUse.Read)
        {
            return false;
        }

        if (outcome != VariableUse.Stored)
        {
            return true;
        }

        var stored = ImmutableArray.CreateBuilder<ReferenceWrite>();
        writes.AddWritesOfStore(end, stored);
        return stored.Count > 0;
    }

    // Through the accessors, whichever of them the use calls
    private bool ChangesThrough(IPropertyReferenceOperation reference, FieldPath path)
    {
        var property = reference.Property;
        if (StructAbiMembers.IsAutoProperty(property))
        {
            var backing = GetBackingField(property);
            var kept = backing is not null && !KeptParameters.HoldsReference(property.Type) && IsKept(path.Add(backing));
            return !kept && reference.Parent is IAssignmentOperation assignment && assignment.Target == reference;
        }

        return (property.GetMethod is { } getter && ChangesReceiver(getter, path)) ||
               (property.SetMethod is { } setter && ChangesReceiver(setter, path));
    }

    private bool ChangesReceiver(IMethodSymbol method, FieldPath path) =>
        !method.IsReadOnly && method.ContainingType is not { IsReadOnly: true } &&
        ChangesIn(method, parameter: null, path);

    // Whether the part at the path lies inside one that the frame keeps
    private bool IsKept(FieldPath path) => path.IsKnown && KeptParameters.IsInside(path.Fields, _kept);

    private static IFieldSymbol? GetBackingField(IPropertySymbol property) => property.ContainingType.GetMembers()
        .AsStackEnumerable()
        .OfType<IFieldSymbol>()
        .FirstOrDefault(property, static (field, owner) =>
            SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, owner));

    // A return of a lambda or a local function may return a reference, which the walk does not follow
    private static bool IsInsideFunction(IOperation use)
    {
        for (var parent = use.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
            {
                return true;
            }
        }

        return false;
    }

    // The fields from the variable down to a use; unknown when the use names a field by another symbol
    private readonly record struct FieldPath(ImmutableArray<IFieldSymbol> Fields, bool IsKnown)
    {
        public static FieldPath Root => new(ImmutableArray<IFieldSymbol>.Empty, IsKnown: true);

        public static FieldPath Unknown => new(ImmutableArray<IFieldSymbol>.Empty, IsKnown: false);

        public string Key
        {
            get
            {
                if (!IsKnown)
                {
                    return "?";
                }

                var key = "";
                foreach (var member in Fields)
                {
                    key += "/" + member.ToDisplayString();
                }

                return key;
            }
        }

        public FieldPath Add(IFieldSymbol field) => IsKnown ? this with { Fields = Fields.Add(field) } : this;
    }
}
