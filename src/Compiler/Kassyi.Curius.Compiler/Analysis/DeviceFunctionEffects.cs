namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Classifies what a call of a <c>[GpuDeviceFunction]</c>, a struct constructor or member, or an intrinsic may write
/// (<see cref="DeviceFunctionEffect"/>), so that <see cref="ExpressionEffects"/> knows which calls can change what
/// another operand of the same expression reads.
/// </summary>
/// <remarks>
/// <para>
/// A function with a body is classified by walking it: every assignment, increment, <c>ref</c> / <c>out</c> argument and
/// call is checked for the variable it writes. A write to a local or by-value parameter of the function (lambdas and
/// local functions inside it included) is invisible to the caller; a write through a <c>ref</c> / <c>out</c> parameter
/// (or to a field of the receiver of a struct member, or to the receiver of a <c>this ref</c> extension) is
/// <see cref="DeviceFunctionEffect.RefParameters"/>; anything else, a local or by-value parameter that a lambda or
/// local function captures from the function around it included, is <see cref="DeviceFunctionEffect.Memory"/>. A
/// constructor that chains with <c>: this(...)</c> also does what the constructor it calls does. A call of a local
/// function declared outside the function that is walked (a sibling) has the effect of that local function. A
/// function in a call cycle is <see cref="DeviceFunctionEffect.Memory"/>, except a local function that only calls
/// itself: it has the effect of its body, and its recursive call adds what the <c>ref</c> / <c>out</c> arguments of
/// the call name.
/// </para>
/// <para>
/// A function without a body (YAML mapped, <c>[CudaIntrinsic]</c>, metadata) is classified by its declaration: the
/// atomics, asynchronous copies, inline PTX, barriers, fences and warp operations are
/// <see cref="DeviceFunctionEffect.Memory"/>; a function with <c>ref</c> / <c>out</c> parameters is
/// <see cref="DeviceFunctionEffect.RefParameters"/>; the math of <c>System</c> (<c>Math</c>, <c>MathF</c>, the methods
/// of the primitive types), <c>System.Numerics</c>, <c>FastMath</c> and the constructors of value types are
/// <see cref="DeviceFunctionEffect.None"/>; any other is <see cref="DeviceFunctionEffect.Memory"/>.
/// </para>
/// <para>
/// [WHY] Every result is cached, also those found while another function is being classified: a function only gets a
/// result that depends on the walk when it is in a cycle, and every function in a cycle is
/// <see cref="DeviceFunctionEffect.Memory"/> whichever is queried first, so the cache does not depend on the order of
/// the queries.
/// </para>
/// </remarks>
internal static class DeviceFunctionEffects
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, DeviceFunctionEffect> s_effects = new();

    /// <summary>What a call of <paramref name="method"/> may write.</summary>
    public static DeviceFunctionEffect Classify(IMethodSymbol method, Compilation compilation)
    {
        var definition = GetDefinition(method);
        return s_effects.For(compilation).TryGetValue(definition, out var cached)
            ? cached
            : Classify(definition, compilation, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default));
    }

    /// <summary>
    /// Whether a call of <paramref name="method"/> (an accessor, an operator or a conversion, or none) may write memory
    /// (<see cref="DeviceFunctionEffect.Memory"/>).
    /// </summary>
    public static bool WritesMemory(IMethodSymbol? method, Compilation compilation) =>
        method != null && Classify(method, compilation).WritesMemory();

    // The declaration of a constructed generic method, or the static method of a reduced extension call
    internal static IMethodSymbol GetDefinition(IMethodSymbol method) => (method.ReducedFrom ?? method).OriginalDefinition;

    internal static DeviceFunctionEffect Classify(IMethodSymbol definition, Compilation compilation,
        HashSet<IMethodSymbol> visiting)
    {
        var cache = s_effects.For(compilation);
        if (cache.TryGetValue(definition, out var cached))
        {
            return cached;
        }

        if (!visiting.Add(definition))
        {
            return DeviceFunctionEffect.Memory;
        }

        // What overrides a virtual method, or implements the member of an interface, may do more than its body or declaration
        var effect = definition.IsVirtual || definition.IsAbstract || IsOpenOverride(definition) ||
                     (!UseSyntaxWalk && RunsStaticConstructor(definition))
            ? DeviceFunctionEffect.Memory
            : FindMacroTargets(definition) is { IsEmpty: false } targets
            ? ClassifyMacro(definition, targets, compilation, visiting)
            : DeviceFunctionBodies.TryGet(definition, compilation, out var bodies)
            ? ClassifyBodies(definition, bodies, compilation, visiting)
            // A function whose body stands here but is not compiled for the device: its declaration does not say what it does
            : HasBodyInSource(definition, compilation)
            ? DeviceFunctionEffect.Memory
            : ImportedDeviceFunctionEffects.Classify(definition, compilation);
        visiting.Remove(definition);
        return cache.GetOrAdd(definition, effect & ~DeviceFunctionEffect.ReadsMemory);
    }

    /// <summary>
    /// What a call of <paramref name="lambda"/> (a node of the compilation) may write. A write to a local it captures is
    /// <see cref="DeviceFunctionEffect.Memory"/>, as for a local function: the caller treats both as able to touch any local.
    /// </summary>
    public static DeviceFunctionEffect ClassifyLambda(AnonymousFunctionExpressionSyntax lambda, SemanticModel model) =>
        ClassifyLambda(lambda, model, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default));

    // visiting holds the functions being classified: a lambda and a local function may call each other
    internal static DeviceFunctionEffect ClassifyLambda(AnonymousFunctionExpressionSyntax lambda, SemanticModel model,
        HashSet<IMethodSymbol> visiting)
    {
        var compilation = model.Compilation;
        if (!compilation.ContainsSyntaxTree(lambda.SyntaxTree) ||
            compilation.GetCachedSemanticModel(lambda.SyntaxTree).GetSymbolInfo(lambda).Symbol is not IMethodSymbol method)
        {
            return DeviceFunctionEffect.Memory;
        }

        // [WHY] A lambda that calls another one twice would classify it twice, at every level
        var cache = s_effects.For(compilation);
        if (cache.TryGetValue(method, out var cached))
        {
            return cached;
        }

        if (!visiting.Add(method))
        {
            return DeviceFunctionEffect.Memory;
        }

        var effect = ClassifyBodies(method, ImmutableArray.Create<SyntaxNode>(lambda.Body), compilation, visiting);
        visiting.Remove(method);
        return cache.GetOrAdd(method, effect & ~DeviceFunctionEffect.ReadsMemory);
    }

    /// <summary>
    /// Whether the first use of a static member or a constructor of <paramref name="type"/> runs code of the user.
    /// </summary>
    // [WHY] Without an explicit static constructor C# does not fix when the static fields are initialized
    internal static bool HasStaticConstructor(INamedTypeSymbol? type) =>
        type is { StaticConstructors: [{ IsImplicitlyDeclared: false }, ..] } && !DeviceIntrinsicEffects.IsInSystem(type);

    // A part of the effect of the function itself, so that no caller has to ask for it
    private static bool RunsStaticConstructor(IMethodSymbol method) =>
        (method.IsStatic || method.MethodKind == MethodKind.Constructor) && HasStaticConstructor(method.ContainingType);

    // An override of a class that a derived class may override again
    private static bool IsOpenOverride(IMethodSymbol method) =>
        method is { IsOverride: true, IsSealed: false, ContainingType: { TypeKind: TypeKind.Class, IsSealed: false } };

    private static bool HasBodyInSource(IMethodSymbol method, Compilation compilation) =>
        method.TryGetDeclaringSyntax<SyntaxNode>(out var syntax) && compilation.ContainsSyntaxTree(syntax.SyntaxTree) &&
        DeviceFunctionBodies.GetBody(syntax) is not null;

    private static DeviceFunctionEffect ClassifyBodies(IMethodSymbol method, ImmutableArray<SyntaxNode> bodies,
        Compilation compilation, HashSet<IMethodSymbol> visiting)
    {
        // The builder of an async function is not looked up
        var effect = method.IsAsync && !UseSyntaxWalk ? DeviceFunctionEffect.Memory : DeviceFunctionEffect.None;
        foreach (var body in bodies)
        {
            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            if (!UseSyntaxWalk)
            {
                effect = Max(effect,
                    new DeviceFunctionOperationWrites(method, body, compilation, visiting).Classify(GetOperation(body, model)));
                continue;
            }

            foreach (var node in body.DescendantNodesAndSelf())
            {
                effect = Max(effect,
                    DeviceFunctionBodyWrites.ClassifyNode(node, method, body, model, compilation, visiting));
                if (effect.WritesMemory())
                {
                    return effect;
                }
            }
        }

        return effect;
    }

    // [GpuOperatorMacro(type, name)]: the device functions that may run in place of the operator
    private static ImmutableArray<ISymbol> FindMacroTargets(IMethodSymbol method) =>
        OperatorMacroSyntax.GetMacroAttribute(method) is
            { ConstructorArguments: [{ Value: INamedTypeSymbol type }, { Value: string name }, ..] }
            ? type.GetMembers(name)
            : ImmutableArray<ISymbol>.Empty;

    // [WHY] The body runs where the operator is not expanded (operator true of a condition) and in C#, the target where
    // it is. What a target writes through its one by-reference parameter is the result of the operator; with a second
    // one it is also given the context variable, which the operator does not name
    private static DeviceFunctionEffect ClassifyMacro(IMethodSymbol definition, ImmutableArray<ISymbol> targets,
        Compilation compilation, HashSet<IMethodSymbol> visiting)
    {
        var effect = DeviceFunctionBodies.TryGet(definition, compilation, out var bodies)
            ? ClassifyBodies(definition, bodies, compilation, visiting)
            : DeviceFunctionEffect.None;
        foreach (var target in targets)
        {
            if (target is not IMethodSymbol method ||
                Classify(GetDefinition(method), compilation, visiting) is var called &&
                (called.WritesMemory() || (called.Writes() && CountReferences(method) > 1)))
            {
                return DeviceFunctionEffect.Memory;
            }

            // What the target writes through its one reference is the result; that it keeps its place is not
            effect = Max(effect, called & DeviceFunctionEffect.Ordered);
        }

        return effect;
    }

    private static int CountReferences(IMethodSymbol method)
    {
        var count = 0;
        foreach (var parameter in method.Parameters)
        {
            count += parameter.RefKind is RefKind.Ref or RefKind.Out ? 1 : 0;
        }

        return count;
    }

    internal static bool UseSyntaxWalk;

    // The body of an expression lambda is read from the lambda, whose operation holds the conversion to its return type
    private static IOperation? GetOperation(SyntaxNode body, SemanticModel model) =>
        body.Parent is AnonymousFunctionExpressionSyntax lambda
            ? model.GetOperation(lambda) switch
            {
                Microsoft.CodeAnalysis.Operations.IAnonymousFunctionOperation function => function.Body,
                Microsoft.CodeAnalysis.Operations.IDelegateCreationOperation
                {
                    Target: Microsoft.CodeAnalysis.Operations.IAnonymousFunctionOperation target
                } => target.Body,
                _ => null
            }
            : model.GetOperation(body);

    internal static DeviceFunctionEffect Max(DeviceFunctionEffect a, DeviceFunctionEffect b) => a | b;
}
