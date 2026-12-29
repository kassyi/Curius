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
/// (<see cref="ReferencePartChanges"/>). So do the fields that the managed code cannot reach (a field of a type that it
/// cannot name, a <c>ref</c> field, a volatile field), which are right as long as the body does not change them. An inline
/// array whose elements contain a reference comes again as a whole: a path of fields cannot name one of its elements.
/// </para>
/// <para>
/// A change of a part that the frame does not keep is reported (CURI0039), and so is a parameter with a part that
/// nothing can pass again: a member without a field, and a struct or type parameter whose fields the compilation does
/// not list.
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
        ((kept.References.IsEmpty && kept.PassedAgain.IsEmpty) ||
         (!ReferencePartChanges.MayChange(parameter, (IMethodSymbol)parameter.ContainingSymbol, kept.Values,
              compilation) &&
          !UnkeptArguments.Exist(parameter, compilation)));

    /// <summary>
    /// Whether a resume passes values of the by-value <paramref name="parameter"/> again, because the frame of its
    /// function cannot keep them, and which: <paramref name="kept"/> is null when it keeps none, and otherwise the
    /// parts that it keeps; the others are in <see cref="KeptParameter.PassedAgain"/>. A span is not a value: the
    /// caller answers for a change of it.
    /// </summary>
    /// <remarks>
    /// The definition decides, as in <see cref="Find"/>, which the lowering asks for the declared function.
    /// </remarks>
    public static bool LosesValues(IParameterSymbol parameter, Compilation compilation, out KeptParameter? kept)
    {
        kept = null;
        var definition = parameter.OriginalDefinition;
        if (!definition.Type.IsRefLikeType || definition.Type.IsSharedMemoryType() ||
            definition.Type.IsSpanOrReadOnlySpan())
        {
            return false;
        }

        if (!TryCollect(definition, compilation, out var parts))
        {
            return true;
        }

        kept = new KeptParameter(definition, parts.Values.ToImmutable(), parts.References.ToImmutable(),
            parts.PassedAgain.ToImmutable());
        return parts.PassedAgain.Count > 0;
    }

    /// <summary>
    /// What the managed frame of a function of <paramref name="caller"/> keeps of the argument that it passes by value to
    /// <paramref name="parameter"/> of a suspending function: the parts that the callee cannot keep itself
    /// (<see cref="LosesValues"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] Which fields a frame can keep depends on the type that declares its function. A field of a private type, or
    /// a private pointer or fixed buffer, is out of reach of a callee of another class, but the function that refers to
    /// it in the same call reaches it. A span inside such a field is not a value, as in <see cref="LosesValues"/>.
    /// </remarks>
    public static KeptArgument GetKeptByCaller(IParameterSymbol parameter, INamedTypeSymbol caller,
        Compilation compilation)
    {
        if (!LosesValues(parameter, compilation, out var kept))
        {
            return KeptArgument.None;
        }

        // The type of the argument, with its type arguments: the frame of the caller names them
        var parts = new PartCollector(caller, compilation);
        if (kept is null || !parts.TryAdd(parameter.Type, ImmutableArray<StructAbiMember>.Empty))
        {
            return KeptArgument.Lost;
        }

        var values = ImmutableArray.CreateBuilder<ImmutableArray<StructAbiMember>>();
        var unkept = ImmutableArray.CreateBuilder<ImmutableArray<StructAbiMember>>();
        foreach (var part in kept.PassedAgain)
        {
            foreach (var value in parts.Values)
            {
                if (StartsWith(value, part))
                {
                    values.Add(value);
                }
            }

            foreach (var again in parts.PassedAgain)
            {
                // The one inside the other
                if (StartsWith(again, part))
                {
                    unkept.Add(again);
                }
                else if (StartsWith(part, again))
                {
                    unkept.Add(part);
                }
            }
        }

        return new KeptArgument(values.ToImmutable(), unkept.ToImmutable());
    }

    /// <summary>
    /// Whether the part at <paramref name="fields"/> (from the variable down) lies inside one of <paramref name="parts"/>.
    /// </summary>
    /// <remarks>
    /// The fields compare by their definitions: the body of a generic struct names those of the open type.
    /// </remarks>
    public static bool IsInside(ImmutableArray<IFieldSymbol> fields, ImmutableArray<ImmutableArray<StructAbiMember>> parts)
    {
        foreach (var part in parts)
        {
            if (part.Length <= fields.Length && StartsWith(fields, part))
            {
                return true;
            }
        }

        return false;
    }

    private static bool StartsWith(ImmutableArray<StructAbiMember> path, ImmutableArray<StructAbiMember> prefix)
    {
        if (path.Length < prefix.Length)
        {
            return false;
        }

        for (var i = 0; i < prefix.Length; i++)
        {
            if (!SymbolEqualityComparer.Default.Equals(path[i].StorageField?.OriginalDefinition,
                    prefix[i].StorageField?.OriginalDefinition))
            {
                return false;
            }
        }

        return true;
    }

    private static bool StartsWith(ImmutableArray<IFieldSymbol> fields, ImmutableArray<StructAbiMember> prefix)
    {
        for (var i = 0; i < prefix.Length; i++)
        {
            if (prefix[i].StorageField is not { } field ||
                !SymbolEqualityComparer.Default.Equals(field.OriginalDefinition, fields[i].OriginalDefinition))
            {
                return false;
            }
        }

        return true;
    }

    // The parts of the parameter, when the frame can hold those without a reference and there is one. [WHY] Also when the
    // managed code reaches none of them: the native frame holds the whole parameter
    private static bool TryCreate(IParameterSymbol parameter, Compilation compilation,
        [NotNullWhen(true)] out KeptParameter? kept)
    {
        kept = TryCollect(parameter, compilation, out var parts) &&
               (parts.Values.Count > 0 || parts.PassedAgain.Count > 0)
            ? new KeptParameter(parameter, parts.Values.ToImmutable(), parts.References.ToImmutable(),
                parts.PassedAgain.ToImmutable())
            : null;
        return kept is not null;
    }

    // Every part of the parameter, when the frame can hold those without a reference
    private static bool TryCollect(IParameterSymbol parameter, Compilation compilation,
        [NotNullWhen(true)] out PartCollector? parts)
    {
        parts = null;
        if (!LivenessRecorder.IsTrackedValue(parameter) || parameter.Type.IsSpanOrReadOnlySpan() ||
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
        using var visits = StructVisits.Start();
        return HoldsReference(type, visits);
    }

    // [WHY] Each struct is searched once (visits), also one that holds itself (CS0523), which the IDE analyzes while it is
    // being typed
    private static bool HoldsReference(ITypeSymbol type, StructVisits visits)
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

        if (!visits.TryVisit(named))
        {
            return false;
        }

        foreach (var member in StructAbiMembers.Get(named))
        {
            if (member.StorageField is not { RefKind: RefKind.None } || HoldsReference(member.Type, visits))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Adds to <paramref name="references"/> the references in the part at <paramref name="path"/>, which the native code
    /// passes again although the managed code cannot reach the part: a span, a <c>ref</c> field or a managed object. The
    /// values beside them stay in the native frame, which holds the whole parameter. An inline array with a reference in
    /// its elements is one part.
    /// </summary>
    public static void AddReferences(ImmutableArray<StructAbiMember> path,
        ImmutableArray<ImmutableArray<StructAbiMember>>.Builder references) =>
        AddReferences(path, references, structs: null);

    private static void AddReferences(ImmutableArray<StructAbiMember> path,
        ImmutableArray<ImmutableArray<StructAbiMember>>.Builder references, StructPath? structs)
    {
        var last = path[path.Length - 1];
        if (last.StorageField is { RefKind: RefKind.None } && !HoldsReference(last.Type))
        {
            return;
        }

        if (last is { StorageField.RefKind: RefKind.None, Type: INamedTypeSymbol { IsValueType: true } named } &&
            !named.IsSpanOrReadOnlySpan() && IsListed(named) && !VariableUses.IsInlineArray(named))
        {
            using var step = StructPath.Enter(structs, named);
            if (step.IsCycle)
            {
                return;
            }

            foreach (var member in StructAbiMembers.Get(named))
            {
                AddReferences(path.Add(member), references, step.Path);
            }

            return;
        }

        references.Add(path);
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

        public ImmutableArray<ImmutableArray<StructAbiMember>>.Builder PassedAgain { get; } =
            ImmutableArray.CreateBuilder<ImmutableArray<StructAbiMember>>();

        public bool TryAdd(ITypeSymbol type, ImmutableArray<StructAbiMember> path) => TryAdd(type, path, structs: null);

        private bool TryAdd(ITypeSymbol type, ImmutableArray<StructAbiMember> path, StructPath? structs)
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

            if (VariableUses.IsInlineArray(named))
            {
                // A path has no index, so it cannot name the values beside the reference of each element. A parameter
                // that is such an array itself has no other part to keep
                if (path.IsEmpty)
                {
                    return false;
                }

                PassedAgain.Add(path);
                return true;
            }

            // A struct that holds itself (CS0523) has no last part
            using var step = StructPath.Enter(structs, named);
            if (step.IsCycle)
            {
                return false;
            }

            foreach (var member in StructAbiMembers.Get(named))
            {
                // A member without a field of its own has no bytes that anything could keep or pass again
                if (member.StorageField is not { } field)
                {
                    return false;
                }

                if (!CanReach(member, field))
                {
                    PassedAgain.Add(path.Add(member));
                }
                else if (!TryAdd(member.Type, path.Add(member), step.Path))
                {
                    return false;
                }
            }

            return true;
        }

        // A field that the managed code names, or reaches through a stub, which takes the type of the field
        private bool CanReach(in StructAbiMember member, IFieldSymbol field)
        {
            if (field.RefKind != RefKind.None)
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
