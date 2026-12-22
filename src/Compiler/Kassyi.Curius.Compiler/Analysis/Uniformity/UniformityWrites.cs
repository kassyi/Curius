using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The walk of <see cref="UniformityRecorder"/> over what an operation writes: it gives the locals and parameters a
/// value index before the graph is solved and marks them written at the node.
/// </summary>
internal static class UniformityWrites
{
    /// <summary>
    /// The locals and parameters that <paramref name="operation"/> writes, written at <paramref name="node"/>.
    /// </summary>
    public static void AllocateTargets(UniformityValues values, UniformityNode node, IOperation operation,
        ControlFlowGraph graph)
    {
        switch (operation)
        {
            case IDeconstructionAssignmentOperation deconstruction:
                AllocateTarget(values, node, deconstruction.Target, graph, isRebind: false);
                break;
            case ISimpleAssignmentOperation
            {
                Target: IFlowCaptureReferenceOperation captureRef,
                Syntax: var syntax
            } when syntax.IsKind(SyntaxKind.CoalesceAssignmentExpression) &&
                   values.TryGetCapturedProperty(graph, captureRef.Id, out var capturedProperty):
                AllocateTarget(values, node, capturedProperty, graph, isRebind: false);
                break;
            case ISimpleAssignmentOperation simple:
                AllocateTarget(values, node, simple.Target, graph, simple.IsRef);
                break;
            case IAssignmentOperation assignment:
                AllocateTarget(values, node, assignment.Target, graph, isRebind: false);
                break;
            case IIncrementOrDecrementOperation increment:
                AllocateTarget(values, node, increment.Target, graph, isRebind: false);
                break;
            case IInvocationOperation invocation:
                AllocateArguments(values, node, invocation, graph);
                break;
            case IObjectCreationOperation creation:
                AllocateCreationArguments(values, node, creation, graph);
                break;
        }
    }

    // A target of a write: the locals and parameters it changes are resolved in UniformityValues.Complete, by
    // UniformityWriteTargets (one table for the recorder and the solver). A member of a struct captured before the value
    // branches also keeps the capture itself written
    private static void AllocateTarget(UniformityValues values, UniformityNode node, IOperation target,
        ControlFlowGraph graph, bool isRebind)
    {
        switch (target)
        {
            case IDeclarationExpressionOperation declaration:
                AllocateTarget(values, node, declaration.Expression, graph, isRebind);
                return;
            case ITupleOperation tuple:
                foreach (var element in tuple.Elements)
                {
                    AllocateTarget(values, node, element, graph, isRebind: false);
                }

                return;
        }

        if (target is IFieldReferenceOperation or IPropertyReferenceOperation &&
            GetStructRoot(target) is IFlowCaptureReferenceOperation capture)
        {
            AddWritten(node, values.CaptureRootOf(capture, graph));
        }

        values.AddPendingWrite(node, target, graph, isRebind);
    }

    /// <summary>The value <paramref name="value"/> written at <paramref name="node"/>, once.</summary>
    public static void AddWritten(UniformityNode node, int value)
    {
        if (!node.Written.Contains(value))
        {
            node.Written.Add(value);
        }
    }

    /// <summary>
    /// Whether <paramref name="invocation"/> calls a member of a struct that Curius defines that may write its receiver
    /// (not <c>readonly</c>).
    /// </summary>
    public static bool WritesReceiver(IInvocationOperation invocation) =>
        invocation is
        {
            TargetMethod: { IsStatic: false, IsReadOnly: false, ContainingType: { IsReadOnly: false } type },
            Instance: not null
        } &&
        EmittedUserTypes.IsEmittedUserType(type);

    private static void AllocateArguments(UniformityValues values, UniformityNode node, IInvocationOperation invocation,
        ControlFlowGraph graph)
    {
        if (WritesReceiver(invocation) && invocation.Instance is { } receiver)
        {
            AllocateTarget(values, node, receiver, graph, isRebind: false);
        }

        AllocateByRefArguments(values, node, invocation.Arguments, graph);
        if (PassesAddress(invocation))
        {
            values.AddAddressWrite(node, invocation);
        }
    }

    private static void AllocateCreationArguments(UniformityValues values, UniformityNode node,
        IObjectCreationOperation creation, ControlFlowGraph graph)
    {
        AllocateByRefArguments(values, node, creation.Arguments, graph);
        if (PassesAddress(creation))
        {
            values.AddAddressWrite(node, creation);
        }
    }

    /// <summary>
    /// Whether the call may write through an address it was given (the table of <see cref="UniformityWriteTargets"/>
    /// cannot say what it changes): an argument or the receiver is, or holds, a pointer or an address (<c>&amp;k</c>,
    /// <c>int*</c>, <c>nint</c>, a struct with such a field). Such a call writes every variable whose address the method
    /// takes.
    /// </summary>
    public static bool PassesAddress(IInvocationOperation invocation) =>
        invocation.Instance is { } receiver && CarriesAddress(receiver) || CarriesAddress(invocation.Arguments);

    /// <summary>Whether the constructor call may write through an address it was given (see the call overload).</summary>
    public static bool PassesAddress(IObjectCreationOperation creation) => CarriesAddress(creation.Arguments);

    private static bool CarriesAddress(ImmutableArray<IArgumentOperation> arguments)
    {
        foreach (var argument in arguments)
        {
            if (CarriesAddress(argument.Value))
            {
                return true;
            }
        }

        return false;
    }

    // An address-of anywhere in the value, or a value whose type holds an address
    private static bool CarriesAddress(IOperation value)
    {
        foreach (var operation in value.DescendantsAndSelf())
        {
            if (operation is IAddressOfOperation)
            {
                return true;
            }
        }

        return value.Type is { } type && HoldsAddress(type, 0);
    }

    // Pointers, function pointers, nint / nuint, arrays of those, and structs (and tuples) with a member of those types; the depth
    // ends a struct that contains itself through a generic argument
    private static bool HoldsAddress(ITypeSymbol type, int depth)
    {
        if (type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer ||
            type.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr)
        {
            return true;
        }

        if (type is IArrayTypeSymbol array)
        {
            return depth <= 8 && HoldsAddress(array.ElementType, depth + 1);
        }

        if (type is not { IsValueType: true, TypeKind: TypeKind.Struct } || type.SpecialType != SpecialType.None)
        {
            return false;
        }

        if (depth > 8)
        {
            return true;
        }

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field && HoldsAddress(field.Type, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static void AllocateByRefArguments(UniformityValues values, UniformityNode node,
        ImmutableArray<IArgumentOperation> arguments, ControlFlowGraph graph)
    {
        foreach (var argument in arguments)
        {
            if (argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out)
            {
                AllocateTarget(values, node, argument.Value, graph, isRebind: false);
            }
        }
    }

    /// <summary>
    /// The local, parameter, <c>this</c> (by its type) or flow capture of struct type whose member target writes (p.X,
    /// p.Inner.Y, X in a member of the struct, the capture that an object initializer or a with expression fills), or
    /// null for any other target.
    /// </summary>
    public static IOperation? GetStructRoot(IOperation target)
    {
        var current = target;
        while (true)
        {
            var instance = current switch
            {
                IFieldReferenceOperation { Instance: { } fieldOwner } => fieldOwner,
                IPropertyReferenceOperation { Instance: { } propertyOwner } => propertyOwner,
                _ => null
            };

            if (instance is not { Type: { IsValueType: true, IsRefLikeType: false } })
            {
                return null;
            }

            if (instance is ILocalReferenceOperation or IParameterReferenceOperation or IInstanceReferenceOperation or
                IFlowCaptureReferenceOperation)
            {
                return instance;
            }

            current = instance;
        }
    }

    /// <summary>
    /// The local, parameter or struct type of <c>this</c> that <paramref name="root"/> names, or null for a flow
    /// capture.
    /// </summary>
    public static ISymbol? GetRootSymbol(IOperation root) => root switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        IInstanceReferenceOperation { Type: { } self } => self,
        _ => null
    };
}
