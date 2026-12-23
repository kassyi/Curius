using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Decides which by-value ref struct parameters of a device function the CPU state machine keeps across a split: the
/// one answer of the analyzer, which reports the others (CURI0039), and of the lowering
/// (<see cref="Lowering.LoweredStateMachine.KeptParameters"/>).
/// </summary>
/// <remarks>
/// <para>
/// [WHY] The caller passes the original arguments again on every resume, so a change of a parameter is lost unless the
/// frame keeps it. The managed frame is a class, which cannot hold a ref struct (CS8345), but it can hold the bytes of
/// the parts that contain no reference. The parts that do contain one (a span) come again with each resume, which is
/// the right value as long as the body does not replace them (<see cref="ReferencePartChanges"/>).
/// </para>
/// <para>
/// A parameter that this cannot keep is refused, never kept in part: one whose references change, one with a
/// <c>ref</c> field, and one with a part that the managed code cannot name.
/// </para>
/// </remarks>
internal static class KeptParameters
{
    /// <summary>
    /// The parameters of <paramref name="method"/> that some statement of its body changes and that can be kept. The
    /// frame keeps each of them whether or not it is live after a split, because the lowering adds splits that the
    /// flow graph does not have (the reconvergence points of <c>Warp.ActiveMask()</c>).
    /// </summary>
    public static ImmutableArray<KeptParameter> Find(IMethodSymbol method, MethodDeclarationSyntax declaration,
        SemanticModel model)
    {
        if (!method.Parameters
                .AsStackEnumerable()
                .Any(static p => LivenessRecorder.IsTrackedParameter(p) && !p.Type.IsSpanOrReadOnlySpan()))
        {
            return ImmutableArray<KeptParameter>.Empty;
        }

        var hasLiveness = new MethodFlowGraph(model, declaration).TryGetLiveness(out var graph, out var liveness);
        var kept = ImmutableArray.CreateBuilder<KeptParameter>();
        foreach (var parameter in method.Parameters)
        {
            // Without a flow graph every change is possible
            if (LivenessRecorder.IsTrackedParameter(parameter) &&
                (!hasLiveness || graph is null || liveness is null || IsChanged(parameter, graph, liveness)) &&
                TryCreate(parameter, model.Compilation, out var created))
            {
                kept.Add(created);
            }
        }

        return kept.ToImmutable();
    }

    /// <summary>Whether <paramref name="parameter"/> can be kept, and its parts when it can.</summary>
    public static bool TryCreate(IParameterSymbol parameter, Compilation compilation,
        [NotNullWhen(true)] out KeptParameter? kept)
    {
        kept = null;
        if (!LivenessRecorder.IsTrackedParameter(parameter) ||
            parameter.ContainingSymbol is not IMethodSymbol { ContainingType: { } within } method ||
            method.HasAttribute(KnownAttributes.GpuKernel))
        {
            return false;
        }

        var parts = new PartCollector(within, compilation);
        if (!parts.TryAdd(parameter.Type, ImmutableArray<StructAbiMember>.Empty) || parts.Values.Count == 0 ||
            (parts.References.Count > 0 && ReferencePartChanges.MayChange(parameter, method, compilation)))
        {
            return false;
        }

        kept = new KeptParameter(parameter, parts.Values.ToImmutable(), parts.References.ToImmutable());
        return true;
    }

    /// <summary>
    /// Whether a value of <paramref name="type"/> contains a reference: a span, a <c>ref</c> field, or a ref struct of
    /// another assembly, whose private fields the compilation does not list.
    /// </summary>
    public static bool HoldsReference(ITypeSymbol type)
    {
        if (type is ITypeParameterSymbol parameter)
        {
            return parameter.AllowsRefLikeType;
        }

        if (!type.IsRefLikeType)
        {
            return false;
        }

        if (type is not INamedTypeSymbol named || !IsListed(named))
        {
            return true;
        }

        foreach (var member in StructAbiMembers.Get(named))
        {
            if (member.StorageField is not { RefKind: RefKind.None } || HoldsReference(member.Type))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the compilation lists every field of the ref struct
    private static bool IsListed(INamedTypeSymbol type) => !type.DeclaringSyntaxReferences.IsEmpty;

    private static bool IsChanged(IParameterSymbol parameter, SplicedFlowGraph graph, LivenessRecorder liveness)
    {
        var index = liveness.IndexOf(parameter);
        if (index < 0)
        {
            return false;
        }

        foreach (var node in graph.Nodes)
        {
            foreach (var flowEvent in liveness.EventsOf(node.Index))
            {
                if (flowEvent.Kind == LivenessEventKind.Change && flowEvent.Local == index)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Whether code in <paramref name="within"/> can take a <c>ref</c> to the field of <paramref name="member"/> by its
    /// name; the managed code reaches any other one through an accessor stub.
    /// </summary>
    public static bool IsNamed(in StructAbiMember member, INamedTypeSymbol within, Compilation compilation) =>
        member.Kind is StructAbiMemberKind.Field or StructAbiMemberKind.FixedBuffer &&
        member.StorageField is { IsReadOnly: false, IsVolatile: false } field &&
        compilation.IsSymbolAccessibleWithin(field, within);

    // The parts of a type, down to the largest ones without a reference
    private sealed class PartCollector(INamedTypeSymbol within, Compilation compilation)
    {
        private readonly bool _allowsUnsafe = compilation.Options is CSharpCompilationOptions { AllowUnsafe: true };

        public ImmutableArray<ImmutableArray<StructAbiMember>>.Builder Values { get; } =
            ImmutableArray.CreateBuilder<ImmutableArray<StructAbiMember>>();

        public ImmutableArray<ImmutableArray<StructAbiMember>>.Builder References { get; } =
            ImmutableArray.CreateBuilder<ImmutableArray<StructAbiMember>>();

        public bool TryAdd(ITypeSymbol type, ImmutableArray<StructAbiMember> path)
        {
            if (!HoldsReference(type))
            {
                Values.Add(path);
                return true;
            }

            if (type is not INamedTypeSymbol named)
            {
                return false;
            }

            if (!IsListed(named))
            {
                References.Add(path);
                return true;
            }

            foreach (var member in StructAbiMembers.Get(named))
            {
                if (!CanReach(member) || !TryAdd(member.Type, path.Add(member)))
                {
                    return false;
                }
            }

            return true;
        }

        // A field that the managed code names, or reaches through a stub, which takes the type of the field
        private bool CanReach(in StructAbiMember member)
        {
            if (member.StorageField is not { RefKind: RefKind.None } field)
            {
                return false;
            }

            if (member.Kind == StructAbiMemberKind.FixedBuffer ||
                field.Type is IPointerTypeSymbol or IFunctionPointerTypeSymbol)
            {
                return _allowsUnsafe && IsNamed(member, within, compilation);
            }

            return !field.IsVolatile && compilation.IsSymbolAccessibleWithin(field.Type, within);
        }
    }
}
