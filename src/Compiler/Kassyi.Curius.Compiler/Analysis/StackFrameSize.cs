using Kassyi.Curius.Compiler.Layout;
using Kassyi.Curius.Compiler.Transpiler.Helpers.StackArrays;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// An estimate of the stack that one function uses on the CPU paths, from its locals, its constant stack arrays and the
/// struct values it passes, returns and creates. Registers, spills and return addresses are left to the margin of the
/// stack check (<see cref="RecursionStackReserve"/>).
/// </summary>
/// <param name="Bytes">The bytes of the whole frame.</param>
/// <param name="ManagedInBody">
/// The part of the managed frame that is allocated while the body runs (<c>stackalloc</c>): the stack check at the start
/// of the body runs before it, while a C++ array is in the frame from the start.
/// </param>
internal readonly record struct StackFrameSize(StackBytes Bytes, long ManagedInBody)
{
    // [WHY] The sizes of the two dialects differ by padding only, which the margin covers
    private static readonly ITranspilerDialect s_dialect = TranspilerDialects.Create("Cpp");

    /// <summary>
    /// The frame of the function with the bodies <paramref name="bodies"/>, lambdas and local functions included.
    /// </summary>
    public static StackFrameSize Of(ImmutableArray<SyntaxNode> bodies, TypeArgumentMap typeArguments,
        Compilation compilation)
    {
        long values = 0;
        long stackAllocs = 0;
        long arrays = 0;
        foreach (var body in bodies)
        {
            if (!compilation.ContainsSyntaxTree(body.SyntaxTree))
            {
                continue;
            }

            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            foreach (var node in RemovedCalls.DescendantNodesThatRun(body, model))
            {
                var bytes = GetStackArrayBytes(node, model, typeArguments);
                // new T[N] is an array on the heap of the managed path
                if (node is ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax)
                {
                    arrays += bytes;
                }
                else
                {
                    stackAllocs += bytes;
                }
            }

            if (model.GetOperation(body) is { } operation)
            {
                values += GetValueBytes(operation, typeArguments);
            }
        }

        var managed = values + stackAllocs;
        return new StackFrameSize(new StackBytes(managed + arrays, managed), stackAllocs);
    }

    private static long GetStackArrayBytes(SyntaxNode node, SemanticModel model, TypeArgumentMap typeArguments) =>
        node is StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax
            or ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or CollectionExpressionSyntax &&
        StackArrayClassifier.TryClassify(node, model, out var array, out _, out _)
            ? (long)array.Length * GetSize(array.ElementType, typeArguments)
            : 0;

    // The locals that operation and the operations inside it declare, and the struct values that need a place of their
    // own: an argument passed by value and the result of a call or a constructor that does not go straight into one
    private static long GetValueBytes(IOperation operation, TypeArgumentMap typeArguments)
    {
        var bytes = 0L;
        foreach (var node in operation.DescendantsAndSelf())
        {
            var type = node switch
            {
                IVariableDeclaratorOperation declarator => GetLocalType(declarator.Symbol),
                ILocalReferenceOperation { IsDeclaration: true } declared => GetLocalType(declared.Local),
                IDeclarationPatternOperation { DeclaredSymbol: ILocalSymbol matched } => GetLocalType(matched),
                IRecursivePatternOperation { DeclaredSymbol: ILocalSymbol matched } => GetLocalType(matched),
                IArgumentOperation { Parameter.RefKind: RefKind.None } argument => GetStructType(argument.Value.Type),
                IInvocationOperation or IObjectCreationOperation or IDefaultValueOperation
                    or IPropertyReferenceOperation or IBinaryOperation or IUnaryOperation or IConversionOperation
                    when !HasPlace(node) => GetStructType(node.Type),
                _ => null
            };
            bytes += type is null ? 0L : GetSize(type, typeArguments);
        }

        return bytes;
    }

    // Whether the value is written straight into a local, an argument or the result, which has its own place
    private static bool HasPlace(IOperation value) =>
        value.Parent is IVariableInitializerOperation or IArgumentOperation or IReturnOperation or IConversionOperation;

    private static ITypeSymbol? GetLocalType(ILocalSymbol local) =>
        local.IsConst || local.IsRef ? null : GetStructType(local.Type);

    // Only a struct, or a type parameter that may be one, is large enough to count
    private static ITypeSymbol? GetStructType(ITypeSymbol? type) =>
        type is { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None or SpecialType.System_Nullable_T }
            or ITypeParameterSymbol
            ? type
            : null;

    private static long GetSize(ITypeSymbol type, TypeArgumentMap typeArguments) =>
        TypeLayoutCalculator.GetDeviceLayout(typeArguments.Substitute(type), s_dialect).Size;
}
