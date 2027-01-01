using Kassyi.Curius.Compiler.Analysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Decides whether a kernel can reach the memory of one of its parameters in a way that no read of it explains: through
/// a pointer (<c>fixed</c>, <c>&amp;</c>), a reference (<c>ref</c>, <c>in</c>, <c>out</c>), or a view or value that it
/// passes on or keeps and the analysis does not follow.
/// </summary>
/// <remarks>
/// A read-only argument (<c>ReadOnlySpan&lt;T&gt;</c>, an <c>in</c> struct) is not a promise that the memory is not
/// written: <c>fixed (int* p = span) { p[1] = 99; }</c> is valid C#, and every other argument that overlaps it sees the
/// write. The launcher may copy two read-only arguments apart only when neither of them escapes. The rule is a
/// whitelist, so that a form the analysis does not know is an escape: every use of the parameter must be a chain of
/// element and member accesses that ends in a plain value (an unmanaged type that holds no pointer) which is used as a
/// value (<see cref="VariableUses"/> lists what reads or writes it), or a <c>foreach</c> over it. A property or indexer
/// with a body, and a <c>GetEnumerator</c>, <c>MoveNext</c> or
/// <c>Current</c> of a <c>foreach</c>, that the user wrote is a call like a device function, and its body may pin the
/// memory and write through the pointer: it is an escape. So are a device function that receives the parameter, a slice
/// of it, a <c>MemoryMarshal</c> or <c>Unsafe</c> call on it and a pattern over it, as the callee and the view that it
/// returns are not followed. Only an auto-property, and a member of <c>System</c>, <c>Microsoft</c> or
/// <c>Kassyi.Curius</c> (the types that the library owns), are known to do no more than read. An assembly that exports
/// device code is not such a library, whatever its namespaces are called: a getter that it exports is code of a user,
/// which may write an array that its struct holds.
/// </remarks>
internal static class ParameterPointerEscape
{
    /// <summary>
    /// Whether <paramref name="parameter"/> of a kernel escapes (see the type remarks). Without a semantic model, or
    /// without the kernel's source, every parameter escapes.
    /// </summary>
    public static bool Escapes(IParameterSymbol parameter, SemanticModel? model) =>
        !EveryUse(parameter, model, static (name, model) => TryGetPlainUse(name, model, out _));

    /// <summary>
    /// Whether the kernel may write memory that it reaches through <paramref name="parameter"/>, also an array that an
    /// element of a read-only view holds: the parameter escapes, or a chain of accesses that starts at it is written.
    /// </summary>
    public static bool MayWriteThrough(IParameterSymbol parameter, SemanticModel? model) =>
        !EveryUse(parameter, model,
            static (name, model) => TryGetPlainUse(name, model, out var isWritten) && !isWritten);

    // Whether <isHarmless> holds for every use of the parameter in the kernel; false without a model or the source
    private static bool EveryUse(IParameterSymbol parameter, SemanticModel? model,
        Func<IdentifierNameSyntax, SemanticModel, bool> isHarmless)
    {
        if (model is null || parameter.ContainingSymbol is not IMethodSymbol method)
        {
            return false;
        }

        // The attribute of a partial kernel may be on the defining part, which has no body. The body of the
        // implementing part uses that part's parameters, under the names that it gives them
        if (method.PartialImplementationPart is { } implementation)
        {
            method = implementation;
            parameter = implementation.Parameters[parameter.Ordinal];
        }

        if (method.DeclaringSyntaxReferences.IsEmpty)
        {
            return false;
        }

        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            // The implementing part may be in another file than the attributed one
            var treeModel = reference.SyntaxTree == model.SyntaxTree
                ? model
                : model.Compilation.GetCachedSemanticModel(reference.SyntaxTree);

            foreach (var node in reference.GetSyntax().DescendantNodes())
            {
                if (node is IdentifierNameSyntax name &&
                    name.Identifier.ValueText == parameter.Name &&
                    IsParameter(name, parameter, treeModel) &&
                    !isHarmless(name, treeModel))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // An unresolved name counts as the parameter: a wrong "not it" would be a silent miss
    private static bool IsParameter(IdentifierNameSyntax name, IParameterSymbol parameter, SemanticModel model) =>
        model.GetSymbolInfo(name).Symbol is not { } symbol || SymbolEqualityComparer.Default.Equals(symbol, parameter);

    // The use is the start of a chain of element and member accesses (a[i], s.X, bag.Data.Span[i], a.Length) whose end
    // is a plain value that is used as a value or assigned (<isWritten>), or the expression of a foreach
    private static bool TryGetPlainUse(IdentifierNameSyntax name, SemanticModel model, out bool isWritten)
    {
        isWritten = false;
        SyntaxNode end = name;
        // The end without the parentheses and the ! around it, which have no operation of their own
        SyntaxNode value = name;
        while (true)
        {
            var parent = end.Parent;
            if (parent is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member &&
                ReferenceEquals(member.Expression, end))
            {
                // A property that the user wrote is a call, and its getter may pin and write
                if (!IsPlainMember(model.GetSymbolInfo(member).Symbol))
                {
                    return false;
                }

                value = end = member;
            }
            else if (parent is ElementAccessExpressionSyntax element && ReferenceEquals(element.Expression, end))
            {
                // An indexer that the user wrote is a call as well
                var indexer = model.GetSymbolInfo(element).Symbol;
                if (indexer is null
                        ? !IsLibraryType(model.GetTypeInfo(element.Expression).Type)
                        : !IsPlainMember(indexer))
                {
                    return false;
                }

                value = end = element;
            }
            else if (parent is ConditionalAccessExpressionSyntax conditional && ReferenceEquals(conditional.Expression, end))
            {
                // a?.X is not followed
                return false;
            }
            else if (parent is ParenthesizedExpressionSyntax or
                     PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
            {
                // ref a[0]! passes a[0] by reference
                end = parent;
            }
            else
            {
                break;
            }
        }

        if (end.Parent is ForEachStatementSyntax loop && ReferenceEquals(loop.Expression, end))
        {
            // The variable is a copy of the element when it is no ref variable; the enumerator that the user wrote is
            // a call, like a property, and so is a conversion of the element, which may take it by reference
            var info = model.GetForEachStatementInfo(loop);
            return !HasReferenceParameter(info.CurrentConversion.MethodSymbol) &&
                !HasReferenceParameter(info.ElementConversion.MethodSymbol) &&
                IsPlainMember(info.GetEnumeratorMethod) &&
                IsPlainMember(info.MoveNextMethod) &&
                IsPlainMember(info.CurrentProperty) &&
                IsPlainMember(info.DisposeMethod) &&
                model.GetDeclaredSymbol(loop) is { RefKind: RefKind.None } variable &&
                IsPlainValue(variable.Type);
        }

        if (model.GetTypeInfo(end).Type is not { } type ||
            !IsPlainValue(type))
        {
            return false;
        }

        return end.Parent switch
        {
            RefExpressionSyntax => false,
            // fixed (int* p = cell) pins what GetPinnableReference of the cell returns
            EqualsValueClauseSyntax { Parent.Parent.Parent: FixedStatementSyntax } => false,
            ArgumentSyntax { RefKindKeyword.RawKind: not (int)SyntaxKind.None } => false,
            // A plain argument still takes an element by reference when the parameter is an in parameter, and so does a
            // conversion of the argument
            ArgumentSyntax argument when model.GetOperation(argument) is not IArgumentOperation
            {
                Parameter.RefKind: RefKind.None
            } => false,
            _ => IsReadOrAssigned(value, model, out isWritten)
        };
    }

    // Whether what stands around the value reads it or assigns to it. The closed table decides, so that a form that it
    // does not list (and &a[0], fixed (int* p = cell), a span over an inline array) is an escape
    private static bool IsReadOrAssigned(SyntaxNode value, SemanticModel model, out bool isWritten)
    {
        isWritten = false;
        if (model.GetOperation(value) is not { } operation)
        {
            return false;
        }

        var use = VariableUses.Follow(operation, static _ => true, out var last);
        isWritten = use == VariableUse.Changed;
        return use is VariableUse.Read or VariableUse.Changed && TakesTheValue(last);
    }

    // Whether the parent of the value takes a copy of it. The table of variable uses also counts code of the user that
    // gets a reference which C# calls read-only as a read, but that code may pin the reference and write: an operator, a
    // conversion or an Add with an in parameter, a view over an inline array, the getters and the Deconstruct that a
    // pattern or a deconstruction runs. A parent that is not listed here is an escape
    private static bool TakesTheValue(IOperation value) => value.Parent switch
    {
        IConversionOperation conversion => conversion.Type?.IsArrayLikeType() != true &&
            !HasReferenceParameter(conversion.OperatorMethod),
        IBinaryOperation binary => !HasReferenceParameter(binary.OperatorMethod),
        IUnaryOperation unary => !HasReferenceParameter(unary.OperatorMethod),
        IIncrementOrDecrementOperation increment => !HasReferenceParameter(increment.OperatorMethod),
        ICompoundAssignmentOperation assignment => !HasReferenceParameter(assignment.OperatorMethod),
        IArgumentOperation argument => argument.Parameter?.RefKind == RefKind.None,
        IIsPatternOperation or ISwitchOperation or ISwitchExpressionOperation or IDeconstructionAssignmentOperation =>
            value.Type is { TypeKind: TypeKind.Enum } or { SpecialType: not SpecialType.None },
        ISimpleAssignmentOperation or ICoalesceAssignmentOperation or IVariableInitializerOperation or
            ISymbolInitializerOperation or IArrayInitializerOperation or IArrayCreationOperation or
            IArrayElementReferenceOperation or IImplicitIndexerReferenceOperation or IRangeOperation or
            IConditionalOperation or ILoopOperation or ICaseClauseOperation or ISwitchExpressionArmOperation or
            ITupleOperation or IReturnOperation or INameOfOperation => true,
        _ => false
    };

    private static bool HasReferenceParameter(IMethodSymbol? method) =>
        method is not null &&
        method.Parameters
            .AsStackEnumerable()
            .Any(static parameter => parameter.RefKind != RefKind.None);

    // A member whose use only reads: no member at all (an array), a field, an auto-property, or a member of a type that the library
    // owns. A property or indexer with a body, and a method (an enumerator), of the user is a call that may pin and write
    private static bool IsPlainMember(ISymbol? symbol)
    {
        // A field is a read of memory, not a call
        if (symbol is null or IFieldSymbol)
        {
            return true;
        }

        var definition = symbol.OriginalDefinition;
        if (definition.DeclaringSyntaxReferences.IsEmpty)
        {
            return IsLibrarySymbol(definition);
        }

        // A call binds to the defining part of a partial property, which has no body; the implementing part decides
        if (definition is IPropertySymbol { IsPartialDefinition: true } partial)
        {
            definition = partial.PartialImplementationPart ?? partial;
        }

        return definition is IPropertySymbol { IsIndexer: false, IsPartialDefinition: false } property &&
            IsAutoProperty(property);
    }

    private static bool IsLibraryType(ITypeSymbol? type) =>
        type is IArrayTypeSymbol || (type is not null && type.DeclaringSyntaxReferences.IsEmpty &&
            IsLibrarySymbol(type));

    // Whether a symbol of metadata belongs to .NET or to Curius, whose members only read
    private static bool IsLibrarySymbol(ISymbol symbol) =>
        IsLibraryNamespace(symbol.ContainingNamespace) &&
        symbol.ContainingAssembly?.HasAttribute(KnownAttributes.GpuDeviceExport) != true;

    private static bool IsLibraryNamespace(INamespaceSymbol? ns)
    {
        // The outermost namespace, and the one directly inside it
        INamespaceSymbol? outermost = null;
        INamespaceSymbol? inner = null;
        while (ns is { IsGlobalNamespace: false })
        {
            inner = outermost;
            outermost = ns;
            ns = ns.ContainingNamespace;
        }

        return outermost is { Name: "System" or "Microsoft" } ||
            (outermost is { Name: "Kassyi" } && inner is { Name: "Curius" });
    }

    // { get; set; } without a body: the compiler writes the accessors, which only read and write the backing field
    private static bool IsAutoProperty(IPropertySymbol property)
    {
        if (property.IsAbstract || property.IsVirtual || property.IsOverride || property.IsExtern ||
            property.ContainingType.TypeKind == TypeKind.Interface)
        {
            return false;
        }

        foreach (var reference in property.DeclaringSyntaxReferences)
        {
            switch (reference.GetSyntax())
            {
                // A positional property of a record
                case ParameterSyntax:
                    break;
                case PropertyDeclarationSyntax { ExpressionBody: null, AccessorList: { } accessors }
                    when accessors.Accessors
                        .AsStackEnumerable()
                        .All(static a => a.Body is null && a.ExpressionBody is null):
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    // The deepest nesting of one generic struct that is followed. A struct that holds a larger construction of itself
    // (CS0523: G<T> holds G<G<T>>) never repeats a construction, so a set of the types seen does not end the walk
    private const int MaxNestingOfOneDefinition = 8;

    /// <summary>
    /// Whether a copy of a value of <paramref name="type"/> reaches no memory: an unmanaged type that holds no pointer,
    /// native integer or function pointer.
    /// </summary>
    public static bool IsPlainValue(ITypeSymbol type) =>
        IsPlainValue(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default),
            new Dictionary<ITypeSymbol, int>(SymbolEqualityComparer.Default));

    // An unmanaged type that holds no pointer, native integer or function pointer: a copy of it cannot reach the memory.
    // A type that nests deeper than MaxNestingOfOneDefinition constructions of one definition is not followed to its end
    // and is no plain value
    private static bool IsPlainValue(ITypeSymbol type, HashSet<ITypeSymbol> visited,
        Dictionary<ITypeSymbol, int> nesting)
    {
        if (type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer ||
            type.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr ||
            !type.IsUnmanagedType)
        {
            return false;
        }

        if (type.SpecialType != SpecialType.None || type.TypeKind == TypeKind.Enum || !visited.Add(type))
        {
            return true;
        }

        var definition = type.OriginalDefinition;
        nesting.TryGetValue(definition, out var depth);
        if (depth >= MaxNestingOfOneDefinition)
        {
            return false;
        }

        nesting[definition] = depth + 1;
        try
        {
            foreach (var member in type.GetMembers())
            {
                if (member is IFieldSymbol { IsStatic: false, IsConst: false } field &&
                    !IsPlainValue(field.Type, visited, nesting))
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            nesting[definition] = depth;
        }
    }
}
