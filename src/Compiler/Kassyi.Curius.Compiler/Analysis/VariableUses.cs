using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>What the parent operation does with a variable, or with a reference to it (<see cref="VariableUses"/>).</summary>
internal enum VariableUse
{
    /// <summary>
    /// The table does not list the parent. The variable may be changed; the caller decides what that costs it.
    /// </summary>
    Unlisted,

    /// <summary>The parent reads the value (or a copy of it), or a reference that C# does not let anyone write through.</summary>
    Read,

    /// <summary>The parent writes the variable.</summary>
    Changed,

    /// <summary>
    /// The parent gives a reference to the variable to a member, a callee or a pointer, which may write through it.
    /// </summary>
    Taken,

    /// <summary>
    /// The parent keeps a reference to the variable in a local: the uses of the local decide.
    /// </summary>
    Stored,

    /// <summary>
    /// The parent makes another span or pointer to the variable from this one (a slice, a conditional value, pointer
    /// arithmetic). A caller that follows them goes on with the parent, as a value that refers to the variable.
    /// </summary>
    Sliced,

    /// <summary>The parent is itself the variable, a part of it or a reference to it: its own parent decides.</summary>
    PassedOn
}

/// <summary>
/// The closed table of what a parent operation does with a variable of a value type: whether it writes it, reads it or
/// passes a reference to it on. It is the only place that lists these forms; a caller decides only what the outcomes that
/// prove neither a write nor a read mean to it.
/// </summary>
/// <remarks>
/// A use is a variable (an instance, a field that is a value, an element of an inline array or a fixed-size buffer, a
/// <c>ref</c> conditional) or a value that refers to one: a writable <c>Span&lt;T&gt;</c> made from an inline array, or a
/// local that holds one, and the name of a fixed-size buffer, which Roslyn gives as a pointer. Any other span or
/// pointer (a parameter, a local that holds a pointer) stands for itself, unless the caller says that it refers to the
/// variable.
/// </remarks>
internal static class VariableUses
{
    /// <summary>
    /// What happens to the variable that <paramref name="reference"/> names there, following the reference through every
    /// parent that passes it on; never <see cref="VariableUse.PassedOn"/>.
    /// </summary>
    /// <param name="reference">The operation that names the variable.</param>
    /// <param name="accessorChanges">
    /// Whether an accessor that is not <c>readonly</c> changes the struct it runs on.
    /// </param>
    /// <param name="use">The last operation that stands for the variable, whose parent gave the answer.</param>
    /// <param name="refersToVariable">
    /// Whether <paramref name="reference"/> is a span or a pointer whose value refers to the variable.
    /// </param>
    public static VariableUse Follow(IOperation reference, Func<IMethodSymbol, bool> accessorChanges,
        out IOperation use, bool refersToVariable = false)
    {
        use = reference;
        while (true)
        {
            var outcome = Classify(use, accessorChanges, refersToVariable && use == reference);
            if (outcome != VariableUse.PassedOn || use.Parent is not { } parent)
            {
                return outcome;
            }

            use = parent;
        }
    }

    /// <summary>What the parent of <paramref name="use"/> does with it.</summary>
    public static VariableUse Classify(IOperation use, Func<IMethodSymbol, bool> accessorChanges,
        bool refersToVariable = false)
    {
        if (use.Parent is not { } parent)
        {
            return VariableUse.Unlisted;
        }

        if (parent is INameOfOperation)
        {
            return VariableUse.Read;
        }

        if (use is IFieldReferenceOperation { Field.IsFixedSizeBuffer: true } ||
            (refersToVariable && use.Type is IPointerTypeSymbol))
        {
            return ClassifyPointer(use, parent);
        }

        return IsSpanOverVariable(use) || (refersToVariable && SpanWriteClassifier.IsWritableSpan(use.Type))
            ? ClassifySpan(use, parent)
            : ClassifyVariable(use, parent, accessorChanges);
    }

    /// <summary>
    /// The local that keeps the reference that <paramref name="use"/> stands for, where <see cref="Classify"/> answers
    /// <see cref="VariableUse.Stored"/>.
    /// </summary>
    public static ILocalSymbol? GetStore(IOperation use) => use.Parent switch
    {
        IVariableInitializerOperation { Parent: IVariableDeclaratorOperation declarator } => declarator.Symbol,
        ISimpleAssignmentOperation { Target: ILocalReferenceOperation target } => target.Local,
        IForEachLoopOperation { LoopControlVariable: IVariableDeclaratorOperation variable } => variable.Symbol,
        _ => null
    };

    // F[i], *F and p->M name what the pointer points to; arithmetic, a cast and a conditional value make another
    // pointer
    private static VariableUse ClassifyPointer(IOperation use, IOperation parent)
    {
        switch (parent)
        {
            case { Kind: OperationKind.None, Syntax: var syntax } when NamesTarget(use, syntax):
                return VariableUse.PassedOn;
            case IParenthesizedOperation or IConditionalOperation:
                return VariableUse.Sliced;
            case IConversionOperation:
                return parent.Type is IPointerTypeSymbol ? VariableUse.Sliced : VariableUse.Taken;
            // p + 1 is a pointer; p - q, p == q and p < q are values
            case IBinaryOperation:
                return parent.Type is IPointerTypeSymbol ? VariableUse.Sliced : VariableUse.Read;
            case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation }:
                return VariableUse.Stored;
            // p = q makes the local hold another pointer; the value of p += 1 and p++ still points to the variable
            case ISimpleAssignmentOperation assignment when assignment.Target == use:
                return VariableUse.Read;
            case ICompoundAssignmentOperation or IIncrementOrDecrementOperation:
                return IsStatement(parent) ? VariableUse.Read : VariableUse.Sliced;
            case ISimpleAssignmentOperation { Target: ILocalReferenceOperation }:
                return ClassifyStore(parent);
            // Passed, or stored elsewhere: whoever holds the pointer can write through it
            default:
                return VariableUse.Taken;
        }
    }

    // *(p = q) = 1: the local keeps the reference, and the value of the assignment is a second one that nobody follows
    private static VariableUse ClassifyStore(IOperation assignment) =>
        IsStatement(assignment) ? VariableUse.Stored : VariableUse.Taken;

    private static bool IsStatement(IOperation operation) => operation.Parent is IExpressionStatementOperation;

    // Roslyn gives the indirection of p->M the syntax of p, the left side of the arrow
    private static bool NamesTarget(IOperation use, SyntaxNode syntax) =>
        syntax is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } ||
        (syntax is ElementAccessExpressionSyntax element && element.Expression.Span.Contains(use.Syntax.Span)) ||
        (syntax.Parent is MemberAccessExpressionSyntax
             { RawKind: (int)SyntaxKind.PointerMemberAccessExpression } arrow &&
         arrow.Expression == syntax);

    // A writable Span over an inline array: (Span<T>)a, a[1..], a slice or a choice of these, and a local that holds one
    private static bool IsSpanOverVariable(IOperation use) =>
        use is IConversionOperation or IInlineArrayAccessOperation or IImplicitIndexerReferenceOperation
            or IInvocationOperation or ILocalReferenceOperation or IConditionalOperation { IsRef: false } &&
        SpanWriteClassifier.IsWritableSpan(use.Type);

    private static VariableUse ClassifySpan(IOperation use, IOperation parent) => parent switch
    {
        // An element is a reference into the variable; Length and IsEmpty are values
        IPropertyReferenceOperation property when property.Instance == use =>
            property.Property.RefKind == RefKind.None ? VariableUse.Read : VariableUse.PassedOn,
        IImplicitIndexerReferenceOperation indexer when indexer.Instance == use => VariableUse.PassedOn,
        IForEachLoopOperation loop when loop.Collection == use => ClassifyLoop(loop),
        IConversionOperation => SpanWriteClassifier.IsWritableSpan(parent.Type) ? VariableUse.PassedOn : VariableUse.Read,
        IConditionalOperation => VariableUse.Sliced,
        IInvocationOperation call when call.Instance == use => SpanWriteClassifier.ClassifyMethod(call.TargetMethod) switch
        {
            SpanMemberKind.Slice1 or SpanMemberKind.Slice2 => VariableUse.Sliced,
            SpanMemberKind.Fill or SpanMemberKind.Clear => VariableUse.Changed,
            _ => VariableUse.Taken
        },
        IVariableInitializerOperation { Parent: IVariableDeclaratorOperation } => VariableUse.Stored,
        // s = other makes the local hold another span
        ISimpleAssignmentOperation assignment when assignment.Target == use => VariableUse.Read,
        ISimpleAssignmentOperation { Target: ILocalReferenceOperation } => ClassifyStore(parent),
        // Passed, or stored elsewhere: whoever holds the span can write through it
        _ => VariableUse.Taken
    };

    private static VariableUse ClassifyVariable(IOperation use, IOperation parent,
        Func<IMethodSymbol, bool> accessorChanges)
    {
        switch (parent)
        {
            // --- The reference is passed on ---
            case IParenthesizedOperation:
                return VariableUse.PassedOn;
            case IConditionalOperation conditional:
                return conditional.IsRef && conditional.Condition != use ? VariableUse.PassedOn : VariableUse.Read;
            case IFieldReferenceOperation field:
                return ClassifyField(use, field);
            case IInlineArrayAccessOperation access:
                return access.Instance == use && !IsReadOnlySpan(access.Type) ? VariableUse.PassedOn : VariableUse.Read;
            // Roslyn wraps the collection of a foreach in a conversion to its own type, which copies nothing
            case IConversionOperation { IsImplicit: true, Parent: IForEachLoopOperation } collection
                when collection.Conversion.IsIdentity:
                // A span that the variable holds refers to other memory, which the loop walks
                return SpanWriteClassifier.IsWritableSpan(use.Type) ? VariableUse.Read : VariableUse.PassedOn;
            case IConversionOperation conversion:
                return conversion.OperatorMethod is null && IsInlineArray(use.Type) &&
                       SpanWriteClassifier.IsWritableSpan(conversion.Type)
                    ? VariableUse.PassedOn
                    : VariableUse.Read;

            // --- A member runs on the variable ---
            case IInvocationOperation invocation when invocation.Instance == use:
                return ClassifyMethodReceiver(use, invocation.TargetMethod);
            case IPropertyReferenceOperation property when property.Instance == use:
                return ClassifyPropertyReceiver(use, property, property.Property, accessorChanges);
            case IImplicitIndexerReferenceOperation indexer:
                return indexer.Instance == use ? ClassifyImplicitIndexer(use, indexer, accessorChanges) : VariableUse.Read;
            case IEventReferenceOperation { Parent: IEventAssignmentOperation }:
                return use.Type is { IsReferenceType: true } ? VariableUse.Read : VariableUse.Taken;

            // --- The variable is written, or a reference to it is stored or passed ---
            case ISimpleAssignmentOperation { IsRef: true } rebinding:
                return ClassifyRebinding(use, rebinding);
            case IAssignmentOperation assignment:
                return assignment.Target == use ? VariableUse.Changed : ClassifyAssignedValue(use, assignment);
            case ITupleOperation tuple:
                return ParameterChanges.IsDeconstructionTarget(tuple) ? VariableUse.Changed : VariableUse.Read;
            case IIncrementOrDecrementOperation:
                return VariableUse.Changed;
            case IAddressOfOperation:
                return VariableUse.Taken;
            case IArgumentOperation argument:
                return ClassifyArgument(argument);
            case IVariableInitializerOperation initializer:
                return ClassifyInitializer(initializer);

            // --- The value is walked by a member that the operation does not name ---
            case IForEachLoopOperation loop when loop.Collection == use && IsInlineArray(use.Type):
                return ClassifyLoop(loop);
            case IForEachLoopOperation or ISpreadOperation:
                // GetEnumerator of a struct that is not readonly may change it
                return IsInlineArray(use.Type) || CannotChangeItself(use.Type) ? VariableUse.Read : VariableUse.Unlisted;
            case IIsPatternOperation or ISwitchOperation or ISwitchExpressionOperation:
                return ClassifyMatched(use, parent, accessorChanges);
            case IConditionalAccessOperation:
                // A?.M() of a Nullable<T> runs on a copy of its value; of a type parameter on the variable
                return use.Type is ITypeParameterSymbol { IsReferenceType: false } ? VariableUse.Unlisted : VariableUse.Read;

            // --- The value is read ---
            case IBinaryOperation or IUnaryOperation or ITupleBinaryOperation or ICoalesceOperation or IIsTypeOperation
                or IRangeOperation or IArrayElementReferenceOperation or IArrayCreationOperation or IArrayInitializerOperation
                or IObjectCreationOperation or IAnonymousObjectCreationOperation or ICollectionExpressionOperation
                or IWithOperation or IInterpolationOperation or IDelegateCreationOperation or IMethodReferenceOperation
                or IEventReferenceOperation or ISymbolInitializerOperation:
            case ILoopOperation or IExpressionStatementOperation or IUsingOperation or ILockOperation or IThrowOperation
                or ICaseClauseOperation or ISwitchExpressionArmOperation or ICatchClauseOperation:
            // return ref of a member that returns by reference passes the reference to the caller of the member, where
            // ClassifyPropertyReceiver follows it
            case IReturnOperation:
                return VariableUse.Read;
            case { Kind: OperationKind.None }:
                return ClassifyUnsafe(use, parent);
            default:
                return VariableUse.Unlisted;
        }
    }

    private static VariableUse ClassifyField(IOperation use, IFieldReferenceOperation field)
    {
        // A field of an object, or of what a pointer points to, is not part of the variable that holds the reference
        if (use.Type is { IsReferenceType: true } or IPointerTypeSymbol)
        {
            return VariableUse.Read;
        }

        // Only rebinding a ref field changes the struct; a write through it changes what it refers to
        if (field.Field.RefKind != RefKind.None)
        {
            return field.Parent is ISimpleAssignmentOperation { IsRef: true } rebinding && rebinding.Target == field
                ? VariableUse.Changed
                : VariableUse.Read;
        }

        return VariableUse.PassedOn;
    }

    // A call on a readonly variable works on a copy, and one through a reference on another object
    private static bool RunsOnTheVariable(IOperation use) =>
        use.Type is not ({ IsReferenceType: true } or IPointerTypeSymbol) && !ReadOnlyReceivers.IsReadOnlyVariable(use);

    private static VariableUse ClassifyMethodReceiver(IOperation use, IMethodSymbol method) =>
        RunsOnTheVariable(use) && MayWriteReceiver(use.Type, method) ? VariableUse.Taken : VariableUse.Read;

    private static VariableUse ClassifyPropertyReceiver(IOperation use, IOperation reference, IPropertySymbol property,
        Func<IMethodSymbol, bool> accessorChanges)
    {
        if (!RunsOnTheVariable(use))
        {
            return VariableUse.Read;
        }

        var (reads, writes) = OperationCalls.GetAccessorUsage(reference, property);
        if (writes && property.SetMethod is { } setter && MayWriteReceiver(use.Type, setter))
        {
            return VariableUse.Taken;
        }

        if (!reads || property.GetMethod is not { } getter || !MayWriteReceiver(use.Type, getter))
        {
            return VariableUse.Read;
        }

        // The body of an accessor that the type argument or an extension block supplies is not looked up
        if (getter.ContainingType is not { IsValueType: true } || accessorChanges(getter))
        {
            return VariableUse.Taken;
        }

        // ref int R => ref A: the use of the property is a use of the variable
        return property.RefKind == RefKind.Ref ? VariableUse.PassedOn : VariableUse.Read;
    }

    // v[^1] and v[1..] read Length, then call the indexer with an int, or Slice
    private static VariableUse ClassifyImplicitIndexer(IOperation use, IImplicitIndexerReferenceOperation indexer,
        Func<IMethodSymbol, bool> accessorChanges)
    {
        if (!RunsOnTheVariable(use))
        {
            return VariableUse.Read;
        }

        if (indexer.LengthSymbol is IPropertySymbol { GetMethod: { } length } && MayWriteReceiver(use.Type, length) &&
            accessorChanges(length))
        {
            return VariableUse.Taken;
        }

        return indexer.IndexerSymbol switch
        {
            IPropertySymbol property => ClassifyPropertyReceiver(use, indexer, property, accessorChanges),
            IMethodSymbol slice => ClassifyMethodReceiver(use, slice),
            _ => VariableUse.Unlisted
        };
    }

    /// <summary>
    /// Whether <paramref name="member"/> (a method or an accessor) takes a receiver that is a writable variable by
    /// reference and may write it, from its declaration alone.
    /// </summary>
    public static bool MayWriteReceiver(ITypeSymbol? receiver, IMethodSymbol member)
    {
        if (member.ContainingType is { IsExtension: true } extension)
        {
            return extension.ExtensionParameter?.RefKind == RefKind.Ref;
        }

        if (member.IsStatic || member.IsReadOnly)
        {
            return false;
        }

        // A member of an interface called through a type parameter runs on the variable (a constrained call); a member of
        // object or ValueType that the struct does not override runs on a boxed copy
        return receiver is ITypeParameterSymbol || member.ContainingType is { IsValueType: true, IsReadOnly: false };
    }

    private static VariableUse ClassifyArgument(IArgumentOperation argument) => argument.Parameter?.RefKind switch
    {
        null => VariableUse.Unlisted,
        // C# makes the callee assign an out parameter
        RefKind.Out => VariableUse.Changed,
        RefKind.Ref => VariableUse.Taken,
        // Only a callee that gives a writable reference back (Unsafe.AsRef) gets around the readonly one
        RefKind.In or RefKind.RefReadOnlyParameter when argument.Parent is IInvocationOperation
        {
            TargetMethod.RefKind: RefKind.Ref
        } => VariableUse.Taken,
        _ => VariableUse.Read
    };

    private static VariableUse ClassifyInitializer(IVariableInitializerOperation initializer) => initializer.Parent switch
    {
        IVariableDeclaratorOperation { Symbol.RefKind: RefKind.Ref } => VariableUse.Stored,
        IVariableDeclaratorOperation { Symbol.IsFixed: true } => VariableUse.Taken,
        _ => VariableUse.Read
    };

    // z = ref v: z refers to another variable from here on, and v is held by z
    private static VariableUse ClassifyRebinding(IOperation use, ISimpleAssignmentOperation rebinding)
    {
        if (rebinding.Value != use || GetRefKind(rebinding.Target) == RefKind.RefReadOnly)
        {
            return VariableUse.Read;
        }

        return rebinding.Target is ILocalReferenceOperation ? VariableUse.Stored : VariableUse.Taken;
    }

    // var (a, b) = v calls Deconstruct of the struct, which may change it
    private static VariableUse ClassifyAssignedValue(IOperation use, IAssignmentOperation assignment) =>
        assignment is IDeconstructionAssignmentOperation && use.Type is not { IsTupleType: true } &&
        !CannotChangeItself(use.Type)
            ? VariableUse.Unlisted
            : VariableUse.Read;

    // foreach (ref int e in a): the loop variable refers to the elements
    private static VariableUse ClassifyLoop(IForEachLoopOperation loop) =>
        loop.LoopControlVariable is IVariableDeclaratorOperation { Symbol.RefKind: RefKind.Ref }
            ? VariableUse.Stored
            : VariableUse.Read;

    // A pattern reads properties of the value it matches (v is { Next: 1 }), on the variable or on a copy of it, which C#
    // leaves to the compiler
    private static VariableUse ClassifyMatched(IOperation use, IOperation match, Func<IMethodSymbol, bool> accessorChanges)
    {
        if (CannotChangeItself(use.Type))
        {
            return VariableUse.Read;
        }

        foreach (var operation in match.Descendants())
        {
            if (operation is IPropertyReferenceOperation
                {
                    Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.PatternInput },
                    Property.GetMethod: { IsReadOnly: false } getter
                } && accessorChanges(getter) ||
                operation is IRecursivePatternOperation { DeconstructSymbol: IMethodSymbol { IsReadOnly: false } })
            {
                return VariableUse.Unlisted;
            }
        }

        return VariableUse.Read;
    }

    // Roslyn has no operation for these unsafe forms: *p, p[i] and p->F read the pointer or the index, stackalloc its size
    private static VariableUse ClassifyUnsafe(IOperation use, IOperation parent) =>
        use.Type is IPointerTypeSymbol ||
        parent.Syntax is ElementAccessExpressionSyntax or StackAllocArrayCreationExpressionSyntax or
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression }
            ? VariableUse.Read
            : VariableUse.Unlisted;

    private static RefKind GetRefKind(IOperation variable) => variable switch
    {
        ILocalReferenceOperation local => local.Local.RefKind,
        IFieldReferenceOperation field => field.Field.RefKind,
        IParameterReferenceOperation parameter => parameter.Parameter.RefKind,
        _ => RefKind.None
    };

    private static bool CannotChangeItself(ITypeSymbol? type) =>
        type is { IsReferenceType: true } or { IsReadOnly: true } or { TypeKind: TypeKind.Enum or TypeKind.Pointer } or
            { SpecialType: not SpecialType.None };

    private static bool IsInlineArray(ITypeSymbol? type) => type?.HasAttribute(KnownAttributes.InlineArray) == true;

    private static bool IsReadOnlySpan(ITypeSymbol? type) => type is INamedTypeSymbol { Name: TypeConstants.ReadOnlySpanType } named &&
                                                             named.ContainingNamespace.IsSystemNamespace();
}
