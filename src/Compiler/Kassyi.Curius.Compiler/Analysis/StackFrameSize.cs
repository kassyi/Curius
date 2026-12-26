using Kassyi.Curius.Compiler.Layout;
using Kassyi.Curius.Compiler.Transpiler.Helpers.StackArrays;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// An estimate of the frame of one function or local function on the CPU paths, from its locals, its constant stack
/// arrays and the struct values it passes, returns and creates. Registers, spills and return addresses are left to the
/// margin of the stack check (<see cref="RecursionStackReserve"/>).
/// </summary>
/// <param name="Bytes">The bytes of the whole frame, the lambdas in it included.</param>
/// <param name="Nested">
/// The part of <paramref name="Bytes"/> in lambdas, whose frames come after the stack check at the start of the body,
/// without the <c>stackalloc</c> of the managed path.
/// </param>
/// <param name="ManagedInBody">
/// The part of the managed frame that is allocated while the body runs (<c>stackalloc</c>): the stack check at the start
/// of the body runs before it, while a C++ array is in the frame from the start.
/// </param>
internal readonly record struct StackFrameSize(StackBytes Bytes, StackBytes Nested, long ManagedInBody)
{
    // [WHY] The sizes of the two dialects differ by padding only, which the margin covers
    private static readonly ITranspilerDialect s_dialect = TranspilerDialects.Create("Cpp");

    /// <summary>The managed frame as it is when the stack check at the start of the body runs.</summary>
    public StackBytes AtCheck => Bytes with { Managed = Bytes.Managed - ManagedInBody };

    /// <summary>What the body adds to the stack after its check, without the functions it calls.</summary>
    public StackBytes AfterCheck => Nested with { Managed = Nested.Managed + ManagedInBody };

    /// <summary>
    /// This frame with <paramref name="bytes"/> more, which a lambda uses when <paramref name="isInLambda"/>, and with
    /// <paramref name="managedInBody"/> more that the managed path allocates while the body runs.
    /// </summary>
    public StackFrameSize Add(StackBytes bytes, bool isInLambda, long managedInBody) =>
        new(Bytes + bytes + new StackBytes(0, managedInBody), isInLambda ? Nested + bytes : Nested,
            ManagedInBody + managedInBody);

    /// <summary>The bytes of the constant stack array that <paramref name="node"/> creates; 0 for another node.</summary>
    public static long GetStackArrayBytes(SyntaxNode node, SemanticModel model, TypeArgumentMap typeArguments) =>
        (IsStackAlloc(node) || node is ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax
            or CollectionExpressionSyntax) &&
        StackArrayClassifier.TryClassify(node, model, out var array, out _, out _)
            ? (long)array.Length * GetSize(array.ElementType, typeArguments)
            : 0;

    private static bool IsStackAlloc(SyntaxNode node) =>
        node is StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax;

    /// <summary>
    /// The bytes of the local that <paramref name="node"/> declares, or of the places of the struct value that it makes:
    /// one for the value unless it initializes a local, one for the copy that a parameter passed by value or a call on a
    /// read-only place takes, and one for the value that the operation is copied from.
    /// </summary>
    /// <remarks>
    /// [WHY] These are the copies that MSVC keeps with the options of the native build, which do not include /Og; g++,
    /// clang and the .NET JIT keep fewer.
    /// </remarks>
    public static long GetValueBytes(IOperation node, TypeArgumentMap typeArguments)
    {
        var declared = node switch
        {
            IVariableDeclaratorOperation declarator => declarator.Symbol,
            ILocalReferenceOperation { IsDeclaration: true } local => local.Local,
            IDeclarationPatternOperation { DeclaredSymbol: ILocalSymbol matched } => matched,
            IRecursivePatternOperation { DeclaredSymbol: ILocalSymbol matched } => matched,
            _ => null
        };
        if (declared is not null)
        {
            return declared.IsConst || declared.IsRef ? 0 : GetStructSize(declared.Type, typeArguments);
        }

        if (node is IForEachLoopOperation { Syntax: CommonForEachStatementSyntax loop, SemanticModel: { } model })
        {
            return GetStructSize(model.GetForEachStatementInfo(loop).GetEnumeratorMethod?.ReturnType, typeArguments);
        }

        if (IsSameValue(node))
        {
            return 0;
        }

        var value = node;
        while (value.Parent is { } parent && IsSameValue(parent))
        {
            value = parent;
        }

        var places = IsPassedByValue(value) || IsDefensiveCopy(value) ? 1 : 0;
        if (!IsPlace(node))
        {
            places += value.Parent is IVariableInitializerOperation ? 0 : 1;
            places += IsMadeInPlace(node) ? 0 : 1;
        }

        return places == 0 ? 0 : places * GetStructSize(node.Type, typeArguments);
    }

    // Whether the operation is a conversion that C# makes without a new value, as the one around default
    private static bool IsSameValue(IOperation node) =>
        node is IConversionOperation { OperatorMethod: null } conversion &&
        (conversion.Operand is IDefaultValueOperation ||
         SymbolEqualityComparer.Default.Equals(conversion.Operand.Type, conversion.Type));

    // Whether the operation names a place that exists already or is no value of its own. Every other operation counts,
    // so a form that is missing here makes the estimate too large, never too small
    private static bool IsPlace(IOperation node) => node switch
    {
        ILocalReferenceOperation or IParameterReferenceOperation or IFieldReferenceOperation
            or IArrayElementReferenceOperation or IInlineArrayAccessOperation or IInstanceReferenceOperation
            or IConditionalAccessInstanceOperation or IDiscardOperation or IDeclarationExpressionOperation
            or ISimpleAssignmentOperation or IObjectOrCollectionInitializerOperation => true,
        IInvocationOperation call => call.TargetMethod.ReturnsByRef || call.TargetMethod.ReturnsByRefReadonly,
        IPropertyReferenceOperation property =>
            property.Property.ReturnsByRef || property.Property.ReturnsByRefReadonly,
        _ => false
    };

    // Whether the value is made where it goes. A function returns a value of its own, new T { ... } and x with { ... }
    // fill one, and ?: and switch choose one, which is then copied. The span of a stackalloc is made in its local
    private static bool IsMadeInPlace(IOperation value) =>
        value is IDefaultValueOperation or IObjectCreationOperation { Initializer: null, Arguments.IsEmpty: true } ||
        IsStackAlloc(value.Syntax);

    // Whether the value is an argument of a parameter without a modifier, of a method or of a user-defined operator
    private static bool IsPassedByValue(IOperation value) => value.Parent switch
    {
        IArgumentOperation argument => argument.Parameter is { RefKind: RefKind.None },
        IBinaryOperation { OperatorMethod: { } method } binary => IsByValue(method, binary.LeftOperand == value ? 0 : 1),
        IUnaryOperation { OperatorMethod: { } method } => IsByValue(method, 0),
        IConversionOperation { OperatorMethod: { } method } => IsByValue(method, 0),
        ICompoundAssignmentOperation { OperatorMethod: { IsStatic: true } method } compound =>
            IsByValue(method, compound.Target == value ? 0 : 1),
        _ => false
    };

    private static bool IsByValue(IMethodSymbol method, int index) =>
        index < method.Parameters.Length && method.Parameters[index].RefKind == RefKind.None;

    // C# calls a member that may write to the struct on a copy when the place is read-only
    private static bool IsDefensiveCopy(IOperation value) =>
        value.Parent switch
        {
            IInvocationOperation call => call.Instance == value && !call.TargetMethod.IsReadOnly,
            IPropertyReferenceOperation { Property.GetMethod: { } getter } property =>
                property.Instance == value && !getter.IsReadOnly,
            _ => false
        } && IsReadOnlyPlace(value);

    private static bool IsReadOnlyPlace(IOperation value) => value switch
    {
        IParameterReferenceOperation { Parameter.RefKind: RefKind.In or RefKind.RefReadOnlyParameter } => true,
        ILocalReferenceOperation { Local.RefKind: RefKind.RefReadOnly } => true,
        IInvocationOperation { TargetMethod.ReturnsByRefReadonly: true } => true,
        IPropertyReferenceOperation { Property.ReturnsByRefReadonly: true } => true,
        IFieldReferenceOperation field =>
            field.Field.IsReadOnly || field.Instance is { } owner && IsReadOnlyPlace(owner),
        IInlineArrayAccessOperation element => IsReadOnlyPlace(element.Instance),
        _ => false
    };

    // Only a struct, or a type parameter that may be one, is large enough to count
    private static long GetStructSize(ITypeSymbol? type, TypeArgumentMap typeArguments) =>
        type is { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None or SpecialType.System_Nullable_T }
            or ITypeParameterSymbol
            ? GetSize(type, typeArguments)
            : 0;

    private static long GetSize(ITypeSymbol type, TypeArgumentMap typeArguments) =>
        TypeLayoutCalculator.GetDeviceLayout(typeArguments.Substitute(type), s_dialect).Size;
}
