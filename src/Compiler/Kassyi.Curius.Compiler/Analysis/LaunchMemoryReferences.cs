using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the references whose variable lies in memory that outlives every state of a CPU state machine: the arrays,
/// spans and structs of them that a launch or a caller passed in, the arrays that the function creates, and the shared
/// memory of the block. The frame keeps the address of such a variable across a split, so C# selects it once, before the
/// split.
/// </summary>
/// <remarks>
/// [WHY] A closed list, and anything else is refused: a variable of the function itself is not at one address in every
/// state (a local that no later state reads is not in the frame, and the managed frame is an object that the garbage
/// collector moves). What the list follows is the value that the address comes from: a call can only return a reference
/// into what its arguments refer to, which is the rule of C# itself (the ref-safe context of a call). A function that
/// returns a reference into an array of its own is the exception; the managed path checks each address when it takes it
/// (<c>ManagedHeldReference</c>).
/// <para>
/// The native frame holds the elements of every array that the function creates (<c>FrameSlotKind.StackStorage</c>). The
/// garbage collector moves such an array on the managed path, whose frame keeps the array and the position instead.
/// </para>
/// <para>
/// A function that suspends hands back a copy of the variable that it returns by reference, in a temporary of the
/// caller's frame, so what it returns is never such a reference.
/// </para>
/// </remarks>
internal static class LaunchMemoryReferences
{
    /// <summary>Whether <paramref name="place"/> is such a reference.</summary>
    /// <param name="place">The reference, or a variable.</param>
    /// <param name="model">The semantic model of <paramref name="place"/>.</param>
    public static bool Contains(IOperation? place, SemanticModel model) =>
        new Search(model).IsPlace(place);

    // Follows the value that an address comes from, through the variables of the function
    private readonly struct Search(SemanticModel model)
    {
        // The variables whose writes are being checked: one that is written from itself (s = s.Slice(1)) adds nothing
        private readonly HashSet<ISymbol> _visited = new(SymbolEqualityComparer.Default);

        // Whether the variable that place names lies in such memory
        public bool IsPlace(IOperation? place) => place switch
        {
            IParenthesizedOperation parenthesized => IsPlace(parenthesized.Operand),
            IArrayElementReferenceOperation element => IsSource(element.ArrayReference),
            IInlineArrayAccessOperation element => IsPlace(element.Instance),
            IFieldReferenceOperation { Field: { IsStatic: false, RefKind: RefKind.None }, Instance: { } instance } =>
                instance.Type is { IsValueType: true } && IsPlace(instance),
            // A split in a branch runs on that branch only, so the lowering cannot take it out of the selection
            IConditionalOperation { IsRef: true, WhenFalse: { } whenFalse } conditional =>
                IsPlace(conditional.WhenTrue) && IsPlace(whenFalse) &&
                !HoldsSplit(conditional.WhenTrue) && !HoldsSplit(whenFalse),
            IInvocationOperation { TargetMethod: { RefKind: not RefKind.None } function } call =>
                !SuspensionAnalysis.IsSuspendingFunction(function, model.Compilation) &&
                ComesFromOperands(function, call.Instance, call.Arguments),
            IPropertyReferenceOperation
                {
                    Property: { RefKind: not RefKind.None, GetMethod: { } getter }
                } property =>
                ComesFromOperands(getter, property.Instance, property.Arguments),
            _ => false
        };

        private bool HoldsSplit(IOperation operation)
        {
            foreach (var part in operation.DescendantsAndSelf())
            {
                if (part is IInvocationOperation call && IsSplit(call, model.Compilation))
                {
                    return true;
                }
            }

            return false;
        }

        // Whether every reference that value holds (an array, a span, the fields of a struct) refers to such memory
        private bool IsSource(IOperation? value)
        {
            switch (value)
            {
                case null:
                    return false;
                case { ConstantValue.HasValue: true } or IDefaultValueOperation:
                    return true;
                case IArrayCreationOperation or ICollectionExpressionOperation { Type: IArrayTypeSymbol }:
                    return IsKeptArray(value.Type);
                case IParenthesizedOperation parenthesized:
                    return IsSource(parenthesized.Operand);
                // The conversions of an array or a span to a span are operators; any other operator runs code of the user
                case IConversionOperation conversion:
                    return (conversion.OperatorMethod is null || conversion.Type.IsSpanOrReadOnlySpan()) &&
                           conversion.Type is not IPointerTypeSymbol && IsSource(conversion.Operand);
                case IParameterReferenceOperation parameter:
                    return parameter.Parameter.ContainingSymbol is IMethodSymbol
                           {
                               MethodKind: not (MethodKind.LambdaMethod or MethodKind.LocalFunction)
                           } && parameter.Parameter.Type is not IPointerTypeSymbol &&
                           KeepsSources(parameter, parameter.Parameter);
                case ILocalReferenceOperation { Local.IsRef: false } local:
                    return KeepsSources(local, local.Local);
                case IFieldReferenceOperation { Field: { IsStatic: false }, Instance: { } instance }:
                    return IsPlace(value) || IsSource(instance);
                case IConditionalOperation { IsRef: false, WhenFalse: { } whenFalse } conditional:
                    return IsSource(conditional.WhenTrue) && IsSource(whenFalse);
                case IObjectCreationOperation { Type.IsValueType: true } creation:
                    return creation.Type.IsSharedMemoryType() ||
                           (AreSources(creation.Arguments) && AreMembersSources(creation.Initializer));
                case IInvocationOperation { TargetMethod: { RefKind: RefKind.None } function } call:
                    return ComesFromOperands(function, call.Instance, call.Arguments);
                case IPropertyReferenceOperation { Property: { RefKind: RefKind.None, GetMethod: { } getter } } property:
                    return ComesFromOperands(getter, property.Instance, property.Arguments);
                default:
                    // The array or the span read out of such memory
                    return IsPlace(value);
            }
        }

        // Whether what function returns can only refer to such memory: to what its arguments and its receiver refer to
        private bool ComesFromOperands(IMethodSymbol function, IOperation? instance,
            ImmutableArray<IArgumentOperation> arguments)
        {
            if (function.MethodKind is not (MethodKind.Ordinary or MethodKind.ReducedExtension or MethodKind.PropertyGet
                    or MethodKind.LocalFunction) ||
                function is { MethodKind: MethodKind.LocalFunction, IsStatic: false } ||
                function.ContainingType.TypeKind == TypeKind.Interface)
            {
                return false;
            }

            if (instance is not null)
            {
                // this is scoped in a struct, so a member returns no reference into it unless it says so
                if (instance.Type is not { IsValueType: true } receiver ||
                    (IsUnscoped(function) && !IsPlace(instance)) ||
                    (HoldsReference(receiver) && !IsSource(instance)))
                {
                    return false;
                }
            }

            return AreSources(arguments);
        }

        private bool AreSources(ImmutableArray<IArgumentOperation> arguments)
        {
            foreach (var argument in arguments)
            {
                var isSource = argument.Parameter switch
                {
                    { RefKind: RefKind.None } parameter =>
                        !HoldsReference(parameter.Type) || IsSource(argument.Value),
                    // An out parameter is scoped: the function returns no reference to it
                    { RefKind: RefKind.Out } => true,
                    { ScopedKind: ScopedKind.ScopedRef } parameter => !HoldsReference(parameter.Type),
                    { } => IsPlace(argument.Value),
                    null => false
                };
                if (!isSource)
                {
                    return false;
                }
            }

            return true;
        }

        private bool AreMembersSources(IObjectOrCollectionInitializerOperation? initializer)
        {
            if (initializer is null)
            {
                return true;
            }

            foreach (var member in initializer.Initializers)
            {
                if (member is not ISimpleAssignmentOperation { IsRef: false } assignment ||
                    (HoldsReference(assignment.Target.Type) && !IsSource(assignment.Value)))
                {
                    return false;
                }
            }

            return true;
        }

        // Whether every write to variable in the function that holds reference stores a source, and nothing else can
        // write it: no reference to it, no lambda or local function
        private bool KeepsSources(IOperation reference, ISymbol variable)
        {
            if (!_visited.Add(variable))
            {
                return true;
            }

            var root = reference;
            while (root.Parent is { } parent)
            {
                root = parent;
            }

            // [WHY] A local without a declarator (the designation of a pattern) gets its value elsewhere
            var isDeclared = variable is IParameterSymbol;
            foreach (var operation in root.Descendants())
            {
                isDeclared |= operation is IVariableDeclaratorOperation { Symbol: { } declared } &&
                              IsSame(declared, variable);
                var isKept = operation switch
                {
                    IVariableDeclaratorOperation declarator when IsSame(declarator.Symbol, variable) =>
                        declarator.GetVariableInitializer() is { } initializer
                            ? IsSource(initializer.Value)
                            : declarator.Parent?.Parent is IVariableDeclarationGroupOperation,
                    ILocalReferenceOperation local when IsSame(local.Local, variable) => IsKeptAt(local),
                    IParameterReferenceOperation parameter when IsSame(parameter.Parameter, variable) =>
                        IsKeptAt(parameter),
                    _ => true
                };
                if (!isKept)
                {
                    return false;
                }
            }

            return isDeclared;
        }

        // Whether the use of a variable at use leaves only sources in it
        private bool IsKeptAt(IOperation use)
        {
            if (IsInNestedFunction(use) || use is ILocalReferenceOperation { IsDeclaration: true })
            {
                return false;
            }

            // The variable itself, or a field of it: h.Inner.Data
            var place = use;
            while (place.Parent is IParenthesizedOperation ||
                   (place.Parent is IFieldReferenceOperation field && field.Instance == place &&
                    place.Type is { IsValueType: true }))
            {
                place = place.Parent;
            }

            // A number in a struct refers to nothing, whoever writes it; a value that is only read stays what it is
            if (place.Type is not { } type || !HoldsReference(type))
            {
                return true;
            }

            return place.Parent switch
            {
                ISimpleAssignmentOperation assignment when assignment.Target == place =>
                    !assignment.IsRef && IsSource(assignment.Value),
                ISimpleAssignmentOperation { IsRef: true } => false,
                IAssignmentOperation assignment when assignment.Target == place => false,
                ITupleOperation or IAddressOfOperation or IVariableInitializerOperation
                {
                    Parent: IVariableDeclaratorOperation { Symbol.IsRef: true }
                } => false,
                IConditionalOperation { IsRef: true } or IReturnOperation => false,
                IArgumentOperation argument => argument.Parameter is
                {
                    RefKind: RefKind.None or RefKind.In or RefKind.RefReadOnlyParameter
                },
                IPropertyReferenceOperation property when property.Instance == place => IsKeptByMember(type, property),
                IInvocationOperation call when call.Instance == place =>
                    IsLibraryView(type) || call.TargetMethod.IsReadOnly,
                _ => true
            };
        }

        // A property that is set stores a value in the struct
        private bool IsKeptByMember(ITypeSymbol type, IPropertyReferenceOperation property) =>
            IsLibraryView(type) ||
            (property.Parent is ISimpleAssignmentOperation assignment && assignment.Target == property
                ? !HoldsReference(property.Type) || IsSource(assignment.Value)
                : property.Property.GetMethod is { IsReadOnly: true });

        // No member of a span or of a SharedMemory<T> changes what it refers to
        private static bool IsLibraryView(ITypeSymbol type) => type.IsSpanOrReadOnlySpan() || type.IsSharedMemoryType();

        private static bool IsSame(ISymbol left, ISymbol right) => SymbolEqualityComparer.Default.Equals(left, right);

        private static bool IsInNestedFunction(IOperation operation)
        {
            for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            {
                if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Whether <paramref name="function"/> may hold a reference into an array that it creates and that the code at the
    /// selection cannot name: one that it passes to a device function that suspends in a span or in a field of a struct,
    /// or one that it selects from through a struct or an expression.
    /// </summary>
    /// <param name="function">The body of the function.</param>
    /// <param name="compilation">The compilation of the function.</param>
    public static bool HidesCreatedArray(IOperation function, Compilation compilation)
    {
        var isSelected = false;
        var isUnnamed = false;
        foreach (var operation in function.Descendants())
        {
            switch (operation)
            {
                case IInvocationOperation call when PassesHidingStruct(call, compilation):
                    return true;
                case IInvocationOperation call when !isSelected && IsSplit(call, compilation):
                    isSelected = IsBesideSelection(call);
                    break;
                case IArrayCreationOperation or ICollectionExpressionOperation { Type: IArrayTypeSymbol }:
                    isUnnamed |= !IsStoredInLocal(operation);
                    break;
                case IVariableDeclaratorOperation { Symbol.Type: { } type }:
                    isUnnamed |= IsHidingStruct(type);
                    break;
            }
        }

        return isSelected && isUnnamed;
    }

    /// <summary>
    /// Whether the managed frame can keep <paramref name="type"/>, an array, with a position in it: a pointer is no type
    /// argument, so not an array of pointers.
    /// </summary>
    /// <param name="type">The type of the array.</param>
    public static bool IsKeptArray(ITypeSymbol? type) =>
        type is IArrayTypeSymbol { ElementType: not (IPointerTypeSymbol or IFunctionPointerTypeSymbol) };

    // Whether the state machine is cut at call
    private static bool IsSplit(IInvocationOperation call, Compilation compilation) =>
        SyncIntrinsicClassifier.Classify(call.TargetMethod).SplitsStateMachine ||
        SuspensionAnalysis.IsSuspendingFunction(call.TargetMethod, compilation);

    // Whether the statement of split, or the condition around it, also selects a variable by reference
    private static bool IsBesideSelection(IOperation split)
    {
        var statement = split;
        while (statement.Parent is { } parent and not IBlockOperation)
        {
            statement = parent;
        }

        foreach (var part in statement.Descendants())
        {
            if (part is IInvocationOperation { TargetMethod.RefKind: not RefKind.None } or
                IPropertyReferenceOperation { Property.RefKind: not RefKind.None } or
                IConditionalOperation { IsRef: true })
            {
                return true;
            }
        }

        return false;
    }

    // Whether call passes an array to a device function that suspends, in a span or in a field of a struct
    private static bool PassesHidingStruct(IInvocationOperation call, Compilation compilation) =>
        SuspensionAnalysis.IsSuspendingFunction(call.TargetMethod, compilation) &&
        call.Arguments
            .AsStackEnumerable()
            .Any(static argument => IsHidingStruct(argument.Parameter?.Type));

    // int[] a = new int[4];
    private static bool IsStoredInLocal(IOperation creation)
    {
        var value = creation;
        while (value.Parent is IParenthesizedOperation or IConversionOperation { Type: IArrayTypeSymbol })
        {
            value = value.Parent;
        }

        return value.Parent is IVariableInitializerOperation;
    }

    // A struct or a span that holds an array
    private static bool IsHidingStruct(ITypeSymbol? type) =>
        type is { TypeKind: TypeKind.Struct } && !type.IsSharedMemoryType() && HoldsReference(type);

    private static bool IsUnscoped(IMethodSymbol function) =>
        HasUnscopedRef(function) || (function.AssociatedSymbol is { } member && HasUnscopedRef(member));

    private static bool HasUnscopedRef(ISymbol symbol) =>
        symbol.GetAttributes()
            .AsStackEnumerable()
            .Any(static attribute => attribute.AttributeClass is { Name: "UnscopedRefAttribute" });

    // Whether a value of the type can refer to memory: a number and a struct of numbers cannot
    private static bool HoldsReference(ITypeSymbol? type)
    {
        switch (type)
        {
            case { SpecialType: not SpecialType.None, IsValueType: true } or { TypeKind: TypeKind.Enum }:
                return false;
            case INamedTypeSymbol { IsValueType: true, IsRefLikeType: false } structure:
                foreach (var member in structure.GetMembers())
                {
                    if (member is IFieldSymbol { IsStatic: false } field &&
                        (field.RefKind != RefKind.None || HoldsReference(field.Type)))
                    {
                        return true;
                    }
                }

                return false;
            // An array, a pointer, a span or another ref struct, a type parameter
            default:
                return true;
        }
    }
}
