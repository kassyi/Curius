using Kassyi.Curius.Compiler.Analysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// A read of a value (an array, a span or another view of memory, a struct) out of a field that sits at an offset its
/// own type's alignment does not divide (<see cref="UnalignedMemberPath"/>). C++ reads such a value with the alignment
/// of its type, which is CUDA error 716 (misaligned address): the value is copied out of the field byte by byte instead
/// (<c>__curius_unaligned_copy</c>), and the code that uses it reads the copy. A write must go to the field itself, a
/// <c>ref</c> must refer to it and a member that is called or selected on it must reach it: none of them is planned.
/// </summary>
internal static class UnalignedValueRead
{
    /// <summary>
    /// Plans the copy of <paramref name="node"/> (<c>p[i].A</c>, the bare name <c>A</c> of a field of this, or
    /// <c>this</c> in the unaligned form of a member): the location is unaligned, its type is a view or a struct that
    /// C++ copies, and C# reads its value.
    /// </summary>
    /// <remarks>
    /// The type is asked first: one type lookup that most fields (numbers, booleans, enums) do not pass, before the
    /// layouts of the chain of fields that <see cref="UnalignedMemberPath.TryFind"/> reads.
    /// </remarks>
    public static bool TryPlan(ExpressionSyntax node, SemanticModel model, ITranspilerDialect dialect,
        UnalignedReferences references, out UnalignedMemberPath path)
    {
        path = default;
        if (node is not (MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression }
                or IdentifierNameSyntax or ThisExpressionSyntax))
        {
            return false;
        }

        var group = GetTypeGroup(model.GetTypeSymbol(node));
        if (group == TypeGroup.None ||
            !UnalignedMemberPath.TryFind(node, model, dialect, references, out var found) ||
            !IsReadAsValue(node, model) ||
            (group == TypeGroup.Struct && !IsStructValueCopied(node, model)))
        {
            return false;
        }

        path = found;
        return true;
    }

    /// <summary>The kind of value that is copied.</summary>
    private enum TypeGroup : byte
    {
        /// <summary>
        /// Not copied: a number, a boolean, a character, an enum, a pointer, or a shared memory handle.
        /// </summary>
        None,

        /// <summary>
        /// An array, a span, <c>ArraySegment</c>, <c>Memory</c>, <c>ImmutableArray</c>, or a <c>Nullable</c> of one.
        /// </summary>
        View,

        /// <summary>
        /// Any other struct: a user struct, <c>Nullable&lt;T&gt;</c>, a tuple, an inline array, a vector.
        /// </summary>
        Struct
    }

    /// <summary>
    /// Whether C# reads the value of <paramref name="node"/>, of a type that is copied when it is read out of an unaligned
    /// location: what <see cref="TryPlan"/> asks, for a location that is no path of fields (an element of an
    /// <c>[InlineArray]</c>, a field selected through a pointer).
    /// </summary>
    internal static bool ReadsCopiedValue(ExpressionSyntax node, SemanticModel model) =>
        GetTypeGroup(model.GetTypeSymbol(node)) switch
        {
            TypeGroup.None => false,
            TypeGroup.Struct => IsReadAsValue(node, model) && IsStructValueCopied(node, model),
            _ => IsReadAsValue(node, model)
        };

    /// <summary>Whether a value of <paramref name="type"/> is copied when it is read out of an unaligned field.</summary>
    internal static bool IsCopiedType(ITypeSymbol type) => GetTypeGroup(type) != TypeGroup.None;

    private static TypeGroup GetTypeGroup(ITypeSymbol? type)
    {
        if (type is null)
        {
            return TypeGroup.None;
        }

        if (type.TryGetArrayLikeElementType(out _) || type.UnwrapNullableArrayLike().IsArrayLikeType())
        {
            return TypeGroup.View;
        }

        // [WHY] A number (int, double, ...) is a struct to Roslyn as well; Nullable<T> is the one special type that is
        // copied
        return type is { TypeKind: TypeKind.Struct } && !type.IsSharedMemoryType() &&
               (type.SpecialType == SpecialType.None ||
                type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            ? TypeGroup.Struct
            : TypeGroup.None;
    }

    /// <summary>
    /// Whether C# reads the value of <paramref name="node"/>: it is neither the target of a write, nor the variable
    /// that a <c>ref</c> or an <c>out</c> refers to, nor the receiver of a member that may write it.
    /// </summary>
    internal static bool IsReadAsValue(ExpressionSyntax node, SemanticModel model)
    {
        // [WHY] A ref expression has no IOperation of its own: the one that wraps the field is the ref local's
        // initializer, the return, the reassignment or the branch of a ref conditional, which all read the variable
        var syntaxParent = node.Parent;
        while (syntaxParent is ParenthesizedExpressionSyntax)
        {
            syntaxParent = syntaxParent.Parent;
        }

        if (syntaxParent is RefExpressionSyntax || model.GetSafeOperation(node) is not { } operation)
        {
            return false;
        }

        while (true)
        {
            var parent = operation.Parent;
            switch (parent)
            {
                case null:
                    return false;
                case IParenthesizedOperation:
                    operation = parent;
                    continue;
                case IFieldReferenceOperation field when field.Instance == operation:
                    // The field of this value is selected: what is read is that field, which the outer operation
                    // decides
                    operation = parent;
                    continue;
                case ISimpleAssignmentOperation assignment:
                    return assignment.Target != operation && !assignment.IsRef;
                case ICompoundAssignmentOperation compound when compound.Target == operation:
                case ICoalesceAssignmentOperation coalesce when coalesce.Target == operation:
                case IIncrementOrDecrementOperation:
                case IAddressOfOperation:
                case IConditionalOperation { IsRef: true }:
                    return false;
                case ITupleOperation tuple:
                    return !ParameterChanges.IsDeconstructionTarget(tuple);
                case IArgumentOperation argument:
                    return argument.Parameter is { RefKind: RefKind.None };
                case IInvocationOperation invocation when invocation.Instance == operation:
                    return IsPropertyValue(operation) || IsValueReceiver(invocation.TargetMethod, operation.Type);
                case IPropertyReferenceOperation property when property.Instance == operation:
                    return IsValueReceiver(property.Property, operation.Type);
                case IImplicitIndexerReferenceOperation indexer when indexer.Instance == operation:
                    return IsValueReceiver(indexer.IndexerSymbol, operation.Type);
                default:
                    return true;
            }
        }
    }

    // An auto-property is a field in C++, but C# calls a method on the value that its getter returns, a copy
    private static bool IsPropertyValue(IOperation operation) =>
        operation is IPropertyReferenceOperation { Property.RefKind: RefKind.None };

    /// <summary>
    /// Whether <paramref name="member"/>, called or read on a value of type <paramref name="receiverType"/>, leaves the
    /// value alone, so that the call may be made on a copy of it.
    /// </summary>
    /// <remarks>
    /// <see cref="IMethodSymbol.IsReadOnly"/> is true for the members of a <c>readonly</c> struct as well, which are
    /// the ones that views of memory have. A member of an extension block takes the value as the block's receiver
    /// parameter, which may be a <c>ref</c>.
    /// </remarks>
    internal static bool IsValueReceiver(ISymbol member, ITypeSymbol? receiverType)
    {
        if (receiverType is { IsReferenceType: true })
        {
            // The copy is a copy of the reference, which names the same elements
            return true;
        }

        if (member.ContainingType is { TypeKind: TypeKind.Extension } block)
        {
            return block.ExtensionParameter is { RefKind: RefKind.None };
        }

        return member switch
        {
            IMethodSymbol method => method.IsReadOnly,
            IPropertySymbol property => (property.GetMethod?.IsReadOnly ?? true) &&
                                        (property.SetMethod?.IsReadOnly ?? true),
            _ => false
        };
    }

    /// <summary>
    /// Whether the value of a struct field that C# reads is read as a whole: the field is not selected from (the field
    /// <c>X</c> of <c>p[i].N.X</c>, <c>HasValue</c> of a <c>Nullable</c> are read in place, with the alignment of the
    /// packed struct that holds them), and is not the receiver of a call whose member needs the struct where it lies.
    /// </summary>
    /// <remarks>
    /// [WHY] A device function and an accessor take the address of their receiver, which a copy would make a different
    /// object: they are made to work on the receiver itself where it lies, and are not planned here. The members of
    /// <c>Nullable&lt;T&gt;</c> have no address to take: <c>GetValueOrDefault()</c> reads a copy.
    /// </remarks>
    /// <param name="node">The location.</param>
    /// <param name="model">Its semantic model.</param>
    private static bool IsStructValueCopied(ExpressionSyntax node, SemanticModel model)
    {
        if (model.GetSafeOperation(node) is not { } operation)
        {
            return false;
        }

        while (operation.Parent is IParenthesizedOperation parenthesized)
        {
            operation = parenthesized;
        }

        return operation.Parent switch
        {
            IFieldReferenceOperation field => field.Instance != operation,
            IPropertyReferenceOperation property => property.Instance != operation,
            // The value of a Nullable is read once, before the test; a struct has no other conditional access
            IConditionalAccessOperation conditional => conditional.Operation == operation,
            IInlineArrayAccessOperation or IImplicitIndexerReferenceOperation => false,
            IInvocationOperation invocation when invocation.Instance == operation => IsPropertyValue(operation) ||
                invocation.TargetMethod.ContainingType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T,
            // A struct that is deconstructed by a method of its own is a receiver: only a tuple is read as a whole
            IDeconstructionAssignmentOperation deconstruction => deconstruction.Value != operation ||
                                                                 operation.Type is { IsTupleType: true },
            // [WHY] The collection of a foreach is not read as a whole: an inline array is iterated over the variable
            // (the body may write it, and the next element is read after that write), which the loop reads element by
            // element; a struct that is enumerated by a method of its own is a receiver
            IForEachLoopOperation loop => loop.Collection != operation,
            _ => true
        };
    }
}
