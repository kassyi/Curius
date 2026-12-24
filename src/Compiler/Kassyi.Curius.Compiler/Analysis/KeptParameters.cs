using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Decides which by-value ref struct parameters of a device function the CPU state machine keeps across a split: the
/// one answer of the analyzer, which reports the others (CURI0039), and of the lowering
/// (<see cref="Lowering.LoweredStateMachine.KeptParameters"/>).
/// </summary>
/// <remarks>
/// <para>
/// [WHY] A by-value parameter is a variable of its own from the moment the function starts, but every resume passes the
/// argument again. It then has the value that the variable of the caller has now: a change of the parameter is lost,
/// and a change of that variable through a <c>ref</c> argument of the same call shows up in the parameter. So the frame
/// keeps every parameter that it can, changed or not. The managed frame is a class or a plain struct, which cannot hold
/// a ref struct (CS8345), but it can hold the bytes of the parts that contain no reference. The parts that do contain
/// one (a span) come again with each resume, which is the right value as long as the body does not replace them
/// (<see cref="ReferencePartChanges"/>).
/// </para>
/// <para>
/// A change of a parameter that this cannot keep whole is reported: one whose references change, one with a
/// <c>ref</c> field, and one with a part that the managed code cannot name.
/// </para>
/// </remarks>
internal static class KeptParameters
{
    /// <summary>
    /// The parameters of <paramref name="method"/> whose values the frame keeps, whether or not one is live after a
    /// split, because the lowering adds splits that the flow graph does not have (the reconvergence points of
    /// <c>Warp.ActiveMask()</c>).
    /// </summary>
    public static ImmutableArray<KeptParameter> Find(IMethodSymbol method, Compilation compilation)
    {
        var kept = ImmutableArray.CreateBuilder<KeptParameter>();
        foreach (var parameter in method.Parameters)
        {
            if (TryCreate(parameter, compilation, out var created))
            {
                kept.Add(created);
            }
        }

        return kept.ToImmutable();
    }

    /// <summary>
    /// Whether <paramref name="parameter"/> has after a split every change that its function made before it, and no
    /// suspending callee gets a later change of it in place of the value it was passed (<see cref="UnkeptArguments"/>).
    /// </summary>
    public static bool KeepsChanges(IParameterSymbol parameter, Compilation compilation) =>
        TryCreate(parameter, compilation, out var kept) &&
        (kept.References.IsEmpty ||
         (!ReferencePartChanges.MayChange(parameter, (IMethodSymbol)parameter.ContainingSymbol, compilation) &&
          !UnkeptArguments.Exist(parameter, compilation)));

    /// <summary>
    /// Whether a resume passes values of the by-value <paramref name="parameter"/> again, because the frame of its
    /// function cannot keep them. A span is not a value: the caller answers for a change of it.
    /// </summary>
    /// <remarks>
    /// The definition decides, as in <see cref="Find"/>, which the lowering asks for the declared function.
    /// </remarks>
    public static bool LosesValues(IParameterSymbol parameter, Compilation compilation)
    {
        var definition = parameter.OriginalDefinition;
        return definition.Type.IsRefLikeType && !definition.Type.IsSharedMemoryType() &&
               !definition.Type.IsSpanOrReadOnlySpan() &&
               !TryCollect(definition, compilation, out _);
    }

    // The parts of the parameter, when the frame can hold those without a reference and there is one
    private static bool TryCreate(IParameterSymbol parameter, Compilation compilation,
        [NotNullWhen(true)] out KeptParameter? kept)
    {
        kept = TryCollect(parameter, compilation, out var parts) && parts.Values.Count > 0
            ? new KeptParameter(parameter, parts.Values.ToImmutable(), parts.References.ToImmutable())
            : null;
        return kept is not null;
    }

    // Every part of the parameter, when the frame can hold those without a reference
    private static bool TryCollect(IParameterSymbol parameter, Compilation compilation,
        [NotNullWhen(true)] out PartCollector? parts)
    {
        parts = null;
        if (!LivenessRecorder.IsTrackedParameter(parameter) || parameter.Type.IsSpanOrReadOnlySpan() ||
            parameter.ContainingSymbol is not IMethodSymbol { ContainingType: { } within } method ||
            method.HasAttribute(KnownAttributes.GpuKernel))
        {
            return false;
        }

        var collector = new PartCollector(within, compilation);
        if (!collector.TryAdd(parameter.Type, ImmutableArray<StructAbiMember>.Empty))
        {
            return false;
        }

        parts = collector;
        return true;
    }

    /// <summary>
    /// Whether a value of <paramref name="type"/> contains a reference: a span, a <c>ref</c> field, an array or another
    /// managed object, or a ref struct of another assembly, whose private fields the compilation does not list.
    /// The bytes of a frame can hold none of them.
    /// </summary>
    public static bool HoldsReference(ITypeSymbol type)
    {
        // Pointers, enums, numbers and the structs made only of these
        if (type.IsUnmanagedType)
        {
            return false;
        }

        if (type is not INamedTypeSymbol { IsValueType: true } named || !IsListed(named))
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

    // Whether the compilation lists every field of the struct
    private static bool IsListed(INamedTypeSymbol type) => !type.DeclaringSyntaxReferences.IsEmpty;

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

            if (type is not INamedTypeSymbol { IsValueType: true } named || !IsListed(named))
            {
                // An array or another object, and a span: the whole part is the reference. Any other type may have
                // values beside its references that nobody can name
                if (!type.IsReferenceType && !type.IsSpanOrReadOnlySpan())
                {
                    return false;
                }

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
