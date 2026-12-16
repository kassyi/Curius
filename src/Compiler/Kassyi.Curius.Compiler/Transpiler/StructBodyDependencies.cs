using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The types named in the bodies that the device definition of a struct emits: the constructors written as factory
/// functions with the instance member initializers they run, the accessors of the computed properties, and the
/// conversion and truth operators emitted after the struct.
/// </summary>
/// <remarks>
/// [WHY] A struct whose constructor creates another struct needs that struct's definition and constructor function in
/// front of its own, although no field and no kernel names it (#1158). The bodies are walked once per struct and
/// compilation; the types of a generic struct are given with its type arguments substituted.
/// </remarks>
internal static class StructBodyDependencies
{
    private static readonly PerCompilationSymbolCache<INamedTypeSymbol, StructTypes> s_types = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, ImmutableArray<(ITypeSymbol Type, Location Origin)>>
        s_testedOperatorTypes = new();

    /// <summary>
    /// The types named in the emitted bodies of <paramref name="structSym"/> that are, or contain, a user struct (an
    /// array-like of one included); the struct itself is not listed. Each comes with the place of the first operation
    /// of that type, where a diagnostic about it is reported.
    /// </summary>
    public static ImmutableArray<(ITypeSymbol Type, Location Origin)> Get(INamedTypeSymbol structSym,
        Compilation compilation) =>
        GetStructTypes(structSym, compilation).Bodies;

    /// <summary>
    /// The types named in the bodies of the truth operators that a condition in an emitted body of
    /// <paramref name="structSym"/> tests and that the definition of their struct does not hold (see
    /// <see cref="GetTestedTruthOperatorTypes(IMethodSymbol, Compilation)"/>); the struct itself is not listed.
    /// </summary>
    /// <remarks>
    /// [WHY] Apart from <see cref="Get"/>: the definitions of these operators come after every struct definition, so the
    /// types must be registered, but they do not order the struct after them.
    /// </remarks>
    public static ImmutableArray<(ITypeSymbol Type, Location Origin)> GetTestedTruthOperatorTypes(
        INamedTypeSymbol structSym, Compilation compilation) =>
        GetStructTypes(structSym, compilation).TestedOperators;

    /// <summary>
    /// The types named in the body of <paramref name="truthOperator"/>, an <c>operator true</c> or <c>operator false</c>
    /// that a condition tests and that the definition of its struct does not hold
    /// (<see cref="StructTruthOperatorEmitter.IsEmittedTruthOperator"/> is false), and in the bodies of the truth operators
    /// of that kind that it tests in turn; its struct is not listed. The method that tests it writes its definition after
    /// the struct definitions (<see cref="StructTruthOperatorEmitter.WriteTestedDefinitions"/>), so these types must be
    /// registered before them.
    /// </summary>
    public static ImmutableArray<(ITypeSymbol Type, Location Origin)> GetTestedTruthOperatorTypes(
        IMethodSymbol truthOperator, Compilation compilation)
    {
        var cache = s_testedOperatorTypes.For(compilation);
        if (cache.TryGetValue(truthOperator, out var cached))
        {
            return cached;
        }

        var types = new BodyTypes(compilation);
        types.AddTestedOperator(truthOperator);
        var tested = new Dictionary<ITypeSymbol, Location>(SymbolEqualityComparer.Default);
        types.WalkTestedOperators(tested);
        return cache.GetOrAdd(truthOperator, ToResult(tested, truthOperator.ContainingType, compilation));
    }

    private static StructTypes GetStructTypes(INamedTypeSymbol structSym, Compilation compilation)
    {
        var cache = s_types.For(compilation);
        return cache.TryGetValue(structSym, out var cached)
            ? cached
            : cache.GetOrAdd(structSym, Collect(structSym, compilation));
    }

    private static StructTypes Collect(INamedTypeSymbol structSym, Compilation compilation)
    {
        var definition = structSym.OriginalDefinition;
        var types = new BodyTypes(compilation);
        foreach (var reference in definition.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is not TypeDeclarationSyntax declaration ||
                !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
            {
                continue;
            }

            var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
            foreach (var member in declaration.Members)
            {
                AddMemberTypes(member, model, compilation, types);
            }
        }

        var tested = new Dictionary<ITypeSymbol, Location>(SymbolEqualityComparer.Default);
        types.WalkTestedOperators(tested);
        return new StructTypes(ToResult(types.Types, structSym, compilation), ToResult(tested, structSym, compilation));
    }

    // The types of the emitted bodies of a struct, and those of the truth operators that they test apart from it
    private readonly record struct StructTypes(
        ImmutableArray<(ITypeSymbol Type, Location Origin)> Bodies,
        ImmutableArray<(ITypeSymbol Type, Location Origin)> TestedOperators);

    // The types with the type arguments of structSym in place of its type parameters, without structSym itself
    private static ImmutableArray<(ITypeSymbol Type, Location Origin)> ToResult(Dictionary<ITypeSymbol, Location> types,
        INamedTypeSymbol structSym, Compilation compilation)
    {
        var definition = structSym.OriginalDefinition;
        var result = ImmutableArray.CreateBuilder<(ITypeSymbol Type, Location Origin)>(types.Count);
        foreach (var entry in types)
        {
            var type = entry.Key;
            if (StructTypeSubstitution.SubstituteTypeParameters(type, structSym, compilation) is { } substituted &&
                !type.IsEqualTo(definition) && !substituted.IsEqualTo(structSym))
            {
                result.Add((substituted, entry.Value));
            }
        }

        return result.ToImmutable();
    }

    /// <summary>
    /// Whether <paramref name="method"/> is a body that the device definition of its struct emits: an emitted
    /// constructor, the accessor of a computed property, an emitted conversion, or an emitted truth operator. Another
    /// method of the struct is a device function of its own, or host code.
    /// </summary>
    public static bool IsEmittedBody(IMethodSymbol method, Compilation compilation) =>
        method.MethodKind switch
        {
            MethodKind.Constructor => StructConstructorEmitter.IsEmittedStructConstructor(method, compilation),
            MethodKind.PropertyGet or MethodKind.PropertySet =>
                method.AssociatedSymbol is IPropertySymbol property && StructPropertyEmitter.HasAccessorFunctions(property),
            MethodKind.Conversion => StructConversionEmitter.IsEmittedStructConversion(method, compilation) ||
                                     StructConversionEmitter.HasRefStructConversionBody(method, compilation),
            MethodKind.UserDefinedOperator => StructTruthOperatorEmitter.IsEmittedTruthOperator(method, compilation),
            _ => false
        };

    // The types of the syntax of one member that the device definition emits as code
    private static void AddMemberTypes(MemberDeclarationSyntax member, SemanticModel model, Compilation compilation,
        BodyTypes types)
    {
        switch (member)
        {
            case FieldDeclarationSyntax field when !field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                                                   !field.Modifiers.Any(SyntaxKind.ConstKeyword):
                foreach (var variable in field.Declaration.Variables)
                {
                    AddTypes(variable.Initializer, model, types);
                }

                break;
            case PropertyDeclarationSyntax property when !property.Modifiers.Any(SyntaxKind.StaticKeyword):
                AddTypes(property.Initializer, model, types);
                if (model.GetDeclaredSymbol(property) is { } propertySymbol &&
                    StructAbiMembers.HasAccessorFunctions(propertySymbol))
                {
                    AddTypes(property.ExpressionBody, model, types);
                    foreach (var accessor in property.AccessorList?.Accessors ?? default)
                    {
                        AddTypes(accessor.Body, model, types);
                        AddTypes(accessor.ExpressionBody, model, types);
                    }
                }

                break;
            case IndexerDeclarationSyntax indexer when model.GetDeclaredSymbol(indexer) is { } indexerSymbol &&
                                                       IndexerAccessorCall.HasAccessorFunctions(indexerSymbol):
                // [WHY] The accessors' signatures name the parameter and result types even when no body uses them
                AddIfStructLike(indexerSymbol.Type, indexer.Type.GetLocation(), types);
                foreach (var parameter in indexer.ParameterList.Parameters)
                {
                    if (model.GetDeclaredSymbol(parameter) is { } parameterSymbol)
                    {
                        AddIfStructLike(parameterSymbol.Type, parameter.GetLocation(), types);
                    }
                }

                AddTypes(indexer.ExpressionBody, model, types);
                foreach (var accessor in indexer.AccessorList?.Accessors ?? default)
                {
                    AddTypes(accessor.Body, model, types);
                    AddTypes(accessor.ExpressionBody, model, types);
                }

                break;
            case ConstructorDeclarationSyntax constructor
                when model.GetDeclaredSymbol(constructor) is { } constructorSymbol &&
                     StructConstructorEmitter.IsEmittedStructConstructor(constructorSymbol, compilation):
                AddTypes(constructor.Initializer, model, types);
                AddTypes(constructor.Body, model, types);
                AddTypes(constructor.ExpressionBody, model, types);
                break;
            case ConversionOperatorDeclarationSyntax conversion
                when model.GetDeclaredSymbol(conversion) is { } conversionSymbol &&
                     (StructConversionEmitter.IsEmittedStructConversion(conversionSymbol, compilation) ||
                      StructConversionEmitter.HasRefStructConversionBody(conversionSymbol, compilation)):
                AddTypes(conversion.Body, model, types);
                AddTypes(conversion.ExpressionBody, model, types);
                break;
            case OperatorDeclarationSyntax truthOperator
                when model.GetDeclaredSymbol(truthOperator) is { } operatorSymbol &&
                     StructTruthOperatorEmitter.IsEmittedTruthOperator(operatorSymbol, compilation):
                AddTypes(truthOperator.Body, model, types);
                AddTypes(truthOperator.ExpressionBody, model, types);
                break;
        }
    }

    // The types of the values and variables that the emitted code of body handles: the type of every operation (a
    // creation, a default value, a conversion, a call result, a local) and of every local it declares
    // [WHY] Operations rather than syntax: a type named only for a constant (Other.Value), as the receiver of a static
    // member (Other.Helper(x)) or inside nameof needs no definition, and a host-only struct named so must not get one
    private static void AddTypes(SyntaxNode? body, SemanticModel model, BodyTypes types)
    {
        if (body != null && model.GetOperation(body) is { } operation)
        {
            AddOperationTypes(operation, types);
        }
    }

    private static void AddOperationTypes(IOperation operation, BodyTypes types)
    {
        // A constant (nameof included) is written as its value
        if (operation.ConstantValue.HasValue)
        {
            return;
        }

        if (operation is IUnaryOperation { OperatorMethod: { } truthOperator } &&
            StructTruthOperatorEmitter.IsTruthOperator(truthOperator))
        {
            types.AddTestedOperator(truthOperator);
        }

        AddIfStructLike(operation.Type, operation, types);
        if (operation is IVariableDeclaratorOperation declarator)
        {
            AddIfStructLike(declarator.Symbol.Type, operation, types);
        }

        foreach (var child in operation.ChildOperations)
        {
            AddOperationTypes(child, types);
        }
    }

    // A type that is, or after the substitution of a type parameter can be, a user struct, a Nullable of one or an
    // array-like of either; the type is kept whole, so that its type arguments are substituted with it
    // [WHY] Unwrapped as StructOrdering.TryGetUserStruct unwraps it: System_Nullable<S> of the prelude needs S defined
    private static void AddIfStructLike(ITypeSymbol? type, IOperation operation, BodyTypes types) =>
        AddIfStructLike(type, operation.Syntax.GetLocation(), types);

    private static void AddIfStructLike(ITypeSymbol? type, Location origin, BodyTypes types)
    {
        var unwrapped = type?.UnwrapNullable();
        var element = unwrapped.TryGetArrayLikeElementType(out var elementType) ? elementType.UnwrapNullable() : unwrapped;
        if (type != null &&
            (element is ITypeParameterSymbol ||
             (element is INamedTypeSymbol named && EmittedUserTypes.IsEmittedUserType(named))) &&
            !types.Types.ContainsKey(type))
        {
            types.Types[type] = origin;
        }
    }

    // The types that a walk found, and the truth operators that the walked bodies test whose definitions are written
    // apart from their structs, after every struct definition of the method that tests them
    // (StructTruthOperatorEmitter.WriteTestedDefinitions): their bodies are walked as well, with the type arguments of
    // their struct in place of its type parameters
    private sealed class BodyTypes
    {
        private readonly Compilation _compilation;
        private readonly HashSet<IMethodSymbol> _testedOperators;
        private readonly ImmutableArray<IMethodSymbol>.Builder _pending;

        // The struct of the operator whose body is walked: the operators that body tests are named with the type
        // parameters of its definition
        private readonly INamedTypeSymbol? _context;

        public BodyTypes(Compilation compilation)
            : this(compilation, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default),
                ImmutableArray.CreateBuilder<IMethodSymbol>(), context: null)
        {
        }

        private BodyTypes(Compilation compilation, HashSet<IMethodSymbol> testedOperators,
            ImmutableArray<IMethodSymbol>.Builder pending, INamedTypeSymbol? context)
        {
            _compilation = compilation;
            _testedOperators = testedOperators;
            _pending = pending;
            _context = context;
        }

        public Dictionary<ITypeSymbol, Location> Types { get; } = new(SymbolEqualityComparer.Default);

        // A truth operator that the definition of its struct holds is walked with that struct. One that an operator body
        // tests is first expressed in the type arguments of that operator's struct, so that the types of its own body
        // come out in those of the struct the walk started from (G<int> tests H<T>, which tests J<T>: H<int>, J<int>)
        public void AddTestedOperator(IMethodSymbol truthOperator)
        {
            truthOperator = StructTruthOperatorEmitter.Resolve(truthOperator, _context, _compilation);
            if (!StructTruthOperatorEmitter.IsEmittedTruthOperator(truthOperator, _compilation) &&
                StructTruthOperatorEmitter.FindGrownFrom(truthOperator, _testedOperators, _compilation) is null &&
                _testedOperators.Add(truthOperator))
            {
                _pending.Add(truthOperator);
            }
        }

        // The types of the bodies of the pending operators into tested; the walk of each may add more operators
        public void WalkTestedOperators(Dictionary<ITypeSymbol, Location> tested)
        {
            for (var i = 0; i < _pending.Count; i++)
            {
                var truthOperator = _pending[i];
                if (!truthOperator.OriginalDefinition.TryGetDeclaringSyntax(out OperatorDeclarationSyntax? declaration) ||
                    !_compilation.ContainsSyntaxTree(declaration.SyntaxTree))
                {
                    continue;
                }

                var model = _compilation.GetCachedSemanticModel(declaration.SyntaxTree);
                var found = new BodyTypes(_compilation, _testedOperators, _pending, truthOperator.ContainingType);
                AddTypes(declaration.Body, model, found);
                AddTypes(declaration.ExpressionBody, model, found);
                foreach (var entry in found.Types)
                {
                    if (StructTypeSubstitution.SubstituteTypeParameters(entry.Key, truthOperator.ContainingType,
                            _compilation) is { } substituted &&
                        !tested.ContainsKey(substituted))
                    {
                        tested[substituted] = entry.Value;
                    }
                }
            }
        }
    }
}
