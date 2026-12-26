using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Whether a <see cref="UniformityAnalysis"/> knows every variable and memory that a reference may name, so that a read
/// through the reference is as variant as they are.
/// </summary>
/// <remarks>
/// The list is closed: a variable, a field held by value in one, and a <c>ref</c> local, context parameter or <c>ref</c>
/// conditional that names only those. Anything else (a getter or a call that returns by reference, a pointer, a
/// <c>ref</c> or <c>static</c> field) may name a variable that was written under its own name. An element is not in the
/// list, because a write to an element of a stack array or of an inline array is not recorded. A field of a
/// <c>ref struct</c> is not in it for the same reason.
/// </remarks>
internal static class FollowedLocations
{
    /// <summary>
    /// Whether everything that binds <paramref name="reference"/> (the context parameter of a <c>Gpu.ForUnroll</c> body)
    /// is followed. Asked after the whole graph is recorded, as a ref local may be bound again later.
    /// </summary>
    public static bool IsFollowed(ISymbol reference, UniformityValues values) =>
        AreBindingsFollowed(reference, new Walk(values));

    private static bool AreBindingsFollowed(ISymbol reference, Walk walk)
    {
        if (!walk.References.Add(reference))
        {
            return true;
        }

        var bindings = walk.Values.GetRefBindings(reference);
        foreach (var (value, graph) in bindings)
        {
            if (!IsFollowed(value, graph, walk))
            {
                return false;
            }
        }

        return !bindings.IsEmpty;
    }

    private static bool IsFollowed(IOperation location, ControlFlowGraph graph, Walk walk) => location switch
    {
        ILocalReferenceOperation { Local: { IsRef: true } refLocal } => AreBindingsFollowed(refLocal, walk),
        IParameterReferenceOperation { Parameter: var parameter } when walk.Values.HasRefBinding(parameter) =>
            AreBindingsFollowed(parameter, walk),
        ILocalReferenceOperation or IParameterReferenceOperation or IInstanceReferenceOperation => true,
        IFieldReferenceOperation
        {
            Field: { IsStatic: false, RefKind: RefKind.None },
            Instance: { Type: { IsValueType: true, IsRefLikeType: false } } owner
        } => IsFollowed(owner, graph, walk),
        IFlowCaptureReferenceOperation capture => AreDefinitionsFollowed(capture, graph, walk),
        _ => false
    };

    // The branches of a ref conditional
    private static bool AreDefinitionsFollowed(IFlowCaptureReferenceOperation capture, ControlFlowGraph graph, Walk walk)
    {
        if (!walk.Captures.Add((graph, capture.Id)))
        {
            return true;
        }

        var definitions = walk.Values.GetCaptureDefinitions(graph, capture.Id);
        foreach (var definition in definitions)
        {
            if (!IsFollowed(definition, graph, walk))
            {
                return false;
            }
        }

        return !definitions.IsEmpty;
    }

    // Each reference and capture is followed once, which ends a cycle (r = ref r2; r2 = ref r)
    private sealed class Walk(UniformityValues values)
    {
        public UniformityValues Values { get; } = values;

        public HashSet<ISymbol> References { get; } = new(SymbolEqualityComparer.Default);

        public HashSet<(ControlFlowGraph Graph, CaptureId Id)> Captures { get; } = new();
    }
}
