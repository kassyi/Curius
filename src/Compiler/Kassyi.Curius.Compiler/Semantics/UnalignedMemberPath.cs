using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The part of a location (<c>p[i].In.I</c>) that C++ cannot refer to directly: a field that sits at an offset that its
/// own type's alignment does not divide, because <c>[StructLayout(Pack = n)]</c> lowered the alignment of the struct
/// that holds it. A reference to such a field is read and written with instructions of the type's natural alignment,
/// which is CUDA error 716 (misaligned address); a reference to the aligned struct around it is safe, and the field is
/// then selected from it (<c>seq.I</c>), which the compiler reads and writes with the alignment of the packed struct.
/// </summary>
/// <param name="Base">
/// The expression outside the outermost such field: the aligned struct that holds it; <see langword="null"/> when that
/// struct is <c>this</c>, written as <c>this.I</c> or as the bare name <c>I</c> in a struct constructor or instance member.
/// </param>
/// <param name="Members">
/// The fields and auto-properties from <paramref name="Base"/> to the end of the location, outermost first. The first one
/// is the parameter or local itself, or the struct type for <c>this</c>, when the location starts at a reference that may
/// be unaligned (<see cref="UnalignedReferences"/>): it stands for the target of the reference
/// (<see cref="StartsAtReference"/>).
/// </param>
internal readonly record struct UnalignedMemberPath(ExpressionSyntax? Base, ImmutableArray<ISymbol> Members)
{
    /// <summary>
    /// Whether <see cref="Base"/> is a reference that may be unaligned: what is bound is the packed wrapper around its
    /// target (<c>*r</c>), and the first of <see cref="Members"/> selects the target from it (<c>.v</c>).
    /// </summary>
    public bool StartsAtReference => IsReferenceTarget(Members[0]);

    /// <summary>Whether <paramref name="member"/> of a path stands for the target of a reference.</summary>
    public static bool IsReferenceTarget(ISymbol member) => member is IParameterSymbol or ILocalSymbol or ITypeSymbol;

    /// <summary>
    /// Whether <paramref name="location"/> names a field whose effective alignment in its struct is lower than the
    /// natural alignment of its type, at any level of a chain of fields, under <paramref name="dialect"/> (the layouts
    /// differ per dialect: a CUDA <c>float2</c> is 8-byte aligned, the C++ one 4). A member is a field or an
    /// auto-property of the native layout. A chain that starts at a <c>ref</c>, <c>out</c> or <c>in</c> variable counts
    /// as well: the struct that it points to is the aligned base to bind, unless the variable is one of
    /// <paramref name="references"/>, whose target is unaligned as a whole.
    /// </summary>
    public static bool TryFind(ExpressionSyntax location, SemanticModel model, ITranspilerDialect dialect,
        UnalignedReferences references, out UnalignedMemberPath path)
    {
        path = default;
        // Each link: the expression that holds the field (null for the bare name of a field of this), the field, whether
        // its offset is unaligned for its type
        var chain = new (ExpressionSyntax? Holder, ISymbol Member, bool IsUnaligned)[CountMaxLinks(location)];
        var length = 0;
        // The outermost unaligned field is the last one found; everything outside it is aligned
        var outermost = -1;
        var current = location.UnwrapParenthesesAndNullForgiving();
        while (true)
        {
            if (current is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access &&
                model.GetSymbol(access) is { } field && (IsInstanceMember(field) || IsNullableValue(field)) &&
                GetHolderType(access, field, model) is INamedTypeSymbol { TypeKind: TypeKind.Struct } owner)
            {
                var unaligned = IsUnaligned(owner, field, dialect);
                chain[length] = (access.Expression, field, unaligned);
                if (unaligned)
                {
                    outermost = length;
                }

                length++;
                current = access.Expression.UnwrapParenthesesAndNullForgiving();
            }
            else if (current is IdentifierNameSyntax &&
                     model.GetSymbol(current) is { } selfField && IsInstanceMember(selfField) &&
                     selfField.ContainingType is { TypeKind: TypeKind.Struct } selfOwner)
            {
                // A field of this, named without this
                var unaligned = IsUnaligned(selfOwner, selfField, dialect);
                chain[length] = (null, selfField, unaligned);
                if (unaligned)
                {
                    outermost = length;
                }

                if (references.IncludesReceiver)
                {
                    outermost = ++length;
                    chain[length] = (null, selfOwner, true);
                }

                break;
            }
            else
            {
                if (GetReferenceTarget(current, model, references) is { } target)
                {
                    chain[length] = (current, target, true);
                    outermost = length;
                }

                break;
            }
        }

        if (outermost < 0)
        {
            return false;
        }

        var holder = chain[outermost].Holder?.UnwrapParenthesesAndNullForgiving();
        if (holder is ThisExpressionSyntax)
        {
            holder = null;
        }

        var members = ImmutableArray.CreateBuilder<ISymbol>(outermost + 1);
        for (var i = outermost; i >= 0; i--)
        {
            members.Add(chain[i].Member);
        }

        path = new UnalignedMemberPath(holder, members.ToImmutable());
        return true;
    }

    // The symbol that stands for the target of the reference that current names, when it may be unaligned
    private static ISymbol? GetReferenceTarget(ExpressionSyntax current, SemanticModel model,
        UnalignedReferences references) =>
        !references.Names(current, model) ? null :
        current is ThisExpressionSyntax ? model.GetTypeSymbol(current) : model.GetSymbol(current);

    // One link at most per member access of the location, one for the bare name at its end and one for a reference
    private static int CountMaxLinks(ExpressionSyntax location)
    {
        var count = 2;
        for (var node = location.UnwrapParenthesesAndNullForgiving();
             node is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access;
             node = access.Expression.UnwrapParenthesesAndNullForgiving())
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// Whether <paramref name="location"/> lies at an offset its alignment does not divide: <see cref="TryFind"/> finds a
    /// path, or a link of its chain of fields selected through a pointer (<c>p-&gt;Inner</c>, <c>p-&gt;Inner.X</c>) is
    /// such a field. A chain through a pointer is no path, as no aligned struct around it can be named, but its location
    /// is unaligned all the same.
    /// </summary>
    public static bool LiesUnaligned(ExpressionSyntax location, SemanticModel model, ITranspilerDialect dialect,
        UnalignedReferences references)
    {
        if (TryFind(location, model, dialect, references, out _))
        {
            return true;
        }

        var current = location.UnwrapParenthesesAndNullForgiving();
        while (current is MemberAccessExpressionSyntax access && model.GetSymbol(access) is { } field &&
               IsInstanceMember(field))
        {
            var holderType = GetHolderType(access, field, model);
            var owner = access.IsKind(SyntaxKind.PointerMemberAccessExpression)
                ? (holderType as IPointerTypeSymbol)?.PointedAtType
                : holderType;
            if (owner is not INamedTypeSymbol { TypeKind: TypeKind.Struct } ownerStruct)
            {
                return false;
            }

            if (IsUnaligned(ownerStruct, field, dialect))
            {
                return true;
            }

            current = access.Expression.UnwrapParenthesesAndNullForgiving();
        }

        return false;
    }

    /// <summary>
    /// Whether a reference to <paramref name="location"/> (<c>ref p[i].I</c>) would be read and written at an address
    /// that the alignment of its type does not divide: a link of its chain of fields and elements of inline arrays and
    /// fixed-size buffers has a lower alignment than the type of the whole location needs. A <c>byte</c> anywhere in a
    /// packed struct is aligned, unlike in <see cref="LiesUnaligned"/>, which asks about the structs on the way too.
    /// So is a member of an element of an array parameter when its offset and the size of the element are multiples of
    /// its alignment (<c>ref p[i].Y</c> of three <c>float</c>s with <c>Pack = 1</c>): the first element of an array is
    /// aligned. A ref conditional is unaligned when one of its branches is, and a call that returns a reference when
    /// one of its by-reference arguments, its receiver or a location that the called function returns is.
    /// </summary>
    /// <remarks>
    /// A chain that starts at a <c>ref</c>, <c>out</c> or <c>in</c> variable starts at an aligned location, unless the
    /// variable is one of <paramref name="references"/>.
    /// </remarks>
    public static bool IsReferenceUnaligned(ExpressionSyntax location, SemanticModel model, ITranspilerDialect dialect,
        UnalignedReferences references)
    {
        if (model.GetTypeSymbol(location) is not { } type)
        {
            return false;
        }

        var needed = TypeLayoutCalculator.GetDeviceLayout(type, dialect).Alignment;
        var lowest = int.MaxValue;
        // Whether every offset and stride on the way is a multiple of the alignment that the location needs
        var staysAligned = true;
        var current = location.UnwrapParenthesesAndNullForgiving();
        while (true)
        {
            if (current is ElementAccessExpressionSyntax element &&
                IsInlineStorage(element.Expression, model))
            {
                staysAligned &= HasStrideOf(needed, element, model, dialect);
                current = element.Expression.UnwrapParenthesesAndNullForgiving();
                continue;
            }

            if (references.Names(current, model) || IsUnalignedSelection(current, model, dialect, references))
            {
                return needed > 1;
            }

            var access = current as MemberAccessExpressionSyntax;
            if ((access is null && current is not IdentifierNameSyntax) || model.GetSymbol(current) is not { } member ||
                !(IsInstanceMember(member) || IsNullableValue(member)))
            {
                break;
            }

            var holder = access is null ? member.ContainingType : GetHolderType(access, member, model);
            var throughPointer = access.IsKind(SyntaxKind.PointerMemberAccessExpression);
            if (throughPointer)
            {
                holder = (holder as IPointerTypeSymbol)?.PointedAtType;
            }

            if (holder is not INamedTypeSymbol { TypeKind: TypeKind.Struct } owner)
            {
                break;
            }

            if (TryGetLayout(owner, member, dialect, out var field))
            {
                lowest = Math.Min(lowest, field.Layout.Alignment);
                staysAligned &= field.Offset % needed == 0;
            }
            else
            {
                staysAligned = false;
            }

            if (access is null || throughPointer)
            {
                // A field of this, named without this
                if (access is null && references.IncludesReceiver)
                {
                    return needed > 1;
                }

                break;
            }

            current = access.Expression.UnwrapParenthesesAndNullForgiving();
        }

        return lowest < needed &&
               !(staysAligned && current is ElementAccessExpressionSyntax root &&
                 IsArrayParameter(root.Expression, model) && HasStrideOf(needed, root, model, dialect));
    }

    // Whether the variable that a ref conditional or a call of a device function selects may be unaligned
    private static bool IsUnalignedSelection(ExpressionSyntax selection, SemanticModel model,
        ITranspilerDialect dialect, UnalignedReferences references)
    {
        switch (selection)
        {
            case ConditionalExpressionSyntax { WhenTrue: RefExpressionSyntax whenTrue, WhenFalse: RefExpressionSyntax whenFalse }:
                return IsReferenceUnaligned(whenTrue.Expression, model, dialect, references) ||
                       IsReferenceUnaligned(whenFalse.Expression, model, dialect, references);

            case InvocationExpressionSyntax call when model.GetSymbol(call) is IMethodSymbol
            {
                RefKind: RefKind.Ref or RefKind.RefReadOnly
            } callee:
                return HasUnalignedOperand(call, callee, model, dialect, references) ||
                       ReturnsUnalignedReference(callee, model, dialect);

            default:
                return false;
        }
    }

    /// <summary>
    /// Whether a location that <paramref name="call"/> passes by reference to <paramref name="callee"/>, or its receiver
    /// when the callee takes its address, may be unaligned.
    /// </summary>
    public static bool HasUnalignedOperand(InvocationExpressionSyntax call, IMethodSymbol callee, SemanticModel model,
        ITranspilerDialect dialect, UnalignedReferences references) =>
        HasUnalignedArgument(call.ArgumentList, callee, model, dialect, references) ||
        IsReceiverUnaligned(call, callee, model, dialect, references);

    /// <summary>
    /// Whether one of the arguments in <paramref name="list"/> passes a location that may be unaligned to a <c>ref</c>,
    /// <c>out</c> or <c>in</c> parameter of <paramref name="callee"/>.
    /// </summary>
    public static bool HasUnalignedArgument(ArgumentListSyntax list, IMethodSymbol callee, SemanticModel model,
        ITranspilerDialect dialect, UnalignedReferences references)
    {
        var arguments = list.Arguments;
        for (var i = 0; i < arguments.Count; i++)
        {
            if (callee.FindParameter(arguments, i) is { RefKind: not RefKind.None } &&
                !IsValue(arguments[i].Expression, model) &&
                IsReferenceUnaligned(arguments[i].Expression, model, dialect, references))
            {
                return true;
            }
        }

        return false;
    }

    // [WHY] An in parameter also takes a value (a property that does not return a reference, Nullable<T>.Value): C# passes
    // an aligned temporary. An expression without an operation counts as a location, which only costs the unaligned form
    private static bool IsValue(ExpressionSyntax argument, SemanticModel model) =>
        model.GetSafeOperation(argument.UnwrapParenthesesAndNullForgiving()) is { } operation && !operation.IsVariable();

    /// <summary>
    /// Whether the receiver of <paramref name="call"/>, of a struct or of an extension method that takes it by
    /// reference, may be unaligned.
    /// </summary>
    public static bool IsReceiverUnaligned(InvocationExpressionSyntax call, IMethodSymbol callee, SemanticModel model,
        ITranspilerDialect dialect, UnalignedReferences references)
    {
        var takesAddress = callee.ReducedFrom is { Parameters: [var first, ..] }
            ? first.RefKind != RefKind.None
            : callee is { IsStatic: false, ContainingType.TypeKind: TypeKind.Struct };
        if (!takesAddress)
        {
            return false;
        }

        return call.Expression.UnwrapParentheses() switch
        {
            MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access =>
                IsReferenceUnaligned(access.Expression, model, dialect, references),
            IdentifierNameSyntax or GenericNameSyntax => references.IncludesReceiver,
            _ => false
        };
    }

    // Whether a function returns a reference to an unaligned location of its own accord (ref int F(P[] p) => ref p[0].I)
    private static bool ReturnsUnalignedReference(IMethodSymbol callee, SemanticModel model, ITranspilerDialect dialect)
    {
        if (!callee.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
            !model.Compilation.ContainsSyntaxTree(declaration.SyntaxTree) ||
            declaration.GetBodyNode() is not { } body)
        {
            return false;
        }

        var bodyModel = model.Compilation.GetSemanticModel(declaration.SyntaxTree);
        foreach (var node in body.DescendantNodesAndSelf())
        {
            // [WHY] A returned call is not followed: a function that returns its own call would be followed for ever. Its
            // reference is a plain T*, as every reference was before
            if (node is RefExpressionSyntax { Parent: ReturnStatementSyntax or ArrowExpressionClauseSyntax } returned &&
                returned.Expression.UnwrapParentheses() is not InvocationExpressionSyntax &&
                IsReferenceUnaligned(returned.Expression, bodyModel, dialect, UnalignedReferences.None))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the elements of the array lie in the struct itself: an inline array or a fixed-size buffer
    private static bool IsInlineStorage(ExpressionSyntax array, SemanticModel model) =>
        model.GetTypeSymbol(array) is { IsValueType: true } type && type.HasAttribute(KnownAttributes.InlineArray) ||
        model.GetSymbol(array.UnwrapParenthesesAndNullForgiving()) is IFieldSymbol { IsFixedSizeBuffer: true };

    private static bool HasStrideOf(int alignment, ElementAccessExpressionSyntax element, SemanticModel model,
        ITranspilerDialect dialect) =>
        model.GetTypeSymbol(element) is { } type &&
        TypeLayoutCalculator.GetDeviceLayout(type, dialect).Size % alignment == 0;

    // [WHY] Not a local or shared memory: the C++ compiler places an array of a packed struct at the alignment of the
    // struct, which is lower
    private static bool IsArrayParameter(ExpressionSyntax array, SemanticModel model) =>
        model.GetSymbol(array.UnwrapParenthesesAndNullForgiving()) is IParameterSymbol { Type: var type } &&
        type.IsArrayLikeType() && !type.IsSharedMemoryType();

    /// <summary>
    /// Whether a field of <paramref name="fields"/>, a chain from a struct to a field of it (each field the member of
    /// the struct that the one before it is the type of), sits at an offset that its alignment does not divide, under
    /// <paramref name="dialect"/>. The chain is then at such an offset as a whole, where it ends in an aligned field of
    /// the struct inside: an address is computed from the first field that is unaligned.
    /// </summary>
    public static bool IsAnyUnaligned(ImmutableArray<IFieldSymbol> fields, ITranspilerDialect dialect)
    {
        foreach (var field in fields)
        {
            if (!field.IsStatic && field.ContainingType is { TypeKind: TypeKind.Struct } owner &&
                IsUnaligned(owner, field, dialect))
            {
                return true;
            }
        }

        return false;
    }

    // [WHY] The value of a null-conditional access (q?.Inner.Twice on a Nullable) has no type in the model: the field
    // tells its struct
    private static ITypeSymbol? GetHolderType(MemberAccessExpressionSyntax access, ISymbol field,
        SemanticModel model) =>
        ConditionalReceiverValue.Is(access.Expression)
            ? field.ContainingType
            : model.GetTypeSymbol(access.Expression);

    // The effective alignment in the owner's layout (lowered by Pack, kept for a CUDA vector) against the natural
    // alignment of the field's type
    private static bool IsUnaligned(INamedTypeSymbol owner, ISymbol member, ITranspilerDialect dialect) =>
        TryGetLayout(owner, member, dialect, out var field) &&
        field.Layout.Alignment < TypeLayoutCalculator.GetDeviceLayout(field.Member.Type, dialect).Alignment;

    private static bool TryGetLayout(INamedTypeSymbol owner, ISymbol member, ITranspilerDialect dialect,
        out FieldLayout field)
    {
        foreach (var laidOut in TypeLayoutCalculator.GetStructLayout(owner, dialect).DeviceFields)
        {
            if (SymbolEqualityComparer.Default.Equals(laidOut.Member.StorageField, member) ||
                SymbolEqualityComparer.Default.Equals(laidOut.Member.Symbol, member))
            {
                field = laidOut;
                return true;
            }
        }

        field = default;
        return false;
    }

    /// <summary>
    /// Whether <paramref name="symbol"/> is <c>Nullable&lt;T&gt;.Value</c>: a property of the BCL that is the field
    /// <c>Value</c> of the C++ struct, so that a chain of members passes through it as through a field. It is no
    /// <see cref="IsInstanceMember"/>, because it has no auto-property of the native layout behind it.
    /// </summary>
    internal static bool IsNullableValue(ISymbol symbol) =>
        symbol is IPropertySymbol { Name: "Value", IsStatic: false, ContainingType: { } owner } &&
        owner.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    /// <summary>
    /// Whether <paramref name="location"/> selects a field, or an auto-property, of the native layout of a struct: by
    /// <c>.</c>, by <c>-&gt;</c>, or as the bare name of a field of <c>this</c>. The struct is the
    /// <see cref="ISymbol.ContainingType"/> of <paramref name="field"/>.
    /// </summary>
    public static bool TryGetField(ExpressionSyntax location, SemanticModel model, [NotNullWhen(true)] out ISymbol? field)
    {
        var selection = location.UnwrapParenthesesAndNullForgiving();
        field = selection is MemberAccessExpressionSyntax or IdentifierNameSyntax
            ? model.GetSymbol(selection)
            : null;
        return field is { ContainingType.TypeKind: TypeKind.Struct } && (IsInstanceMember(field) || IsNullableValue(field));
    }

    // A field or an auto-property of a struct: a member of its native layout, selected by name. A property with an
    // accessor of its own is a call, which a member name cannot express: the location is not a path. The accessor then
    // runs with the address of the struct as it lies, which is a misaligned address when the struct sits at an odd
    // offset of a packed struct (the same as any member function called on such a struct). A ref field is not one
    // either: the packing places the reference; where the struct it refers to lies is decided where the ref was taken,
    // which may be an unaligned member as well (left to #877)
    private static bool IsInstanceMember(ISymbol symbol) => symbol switch
    {
        IFieldSymbol { IsStatic: false, IsConst: false, RefKind: RefKind.None } => true,
        IPropertySymbol { IsStatic: false, IsIndexer: false } property => StructAbiMembers.IsAutoProperty(property),
        _ => false,
    };
}
