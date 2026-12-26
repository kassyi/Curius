using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Adds the members that the generic callees of a body can run on their type arguments
/// (<see cref="HiddenMemberCalls.OfTypeArguments"/>), and those that these members can run on theirs, to the uses of the
/// body (<see cref="ManagedMemberCopies.GetUses"/>).
/// </summary>
/// <remarks>
/// <para>
/// [WHY] The definitions of a program bound the work, not its constructions: a few definitions can name n! constructions,
/// or one whose name has 2^n parts, and C# and .NET accept both. <see cref="ConstructionWalk"/> looks at each construction
/// while its budget lasts. After that, <see cref="DefinitionWalk"/> starts over with definitions only.
/// </para>
/// <para>
/// Whether a member needs a copy depends on its definition, so the second walk misses none. It can add one that no
/// construction runs, because it does not know which type arguments come together.
/// </para>
/// <para>
/// The invariant: whatever the forms of its type arguments, the types that <see cref="ConstructionWalk"/> finds for a
/// body have no more names and members together than its budget. Each type is counted at one place, before anything
/// reads it. Its names are then read once for each of its members, so an interface with thousands of members on a type
/// with thousands of names is slow, but ends.
/// </para>
/// </remarks>
internal static class TypeArgumentMembers
{
    // The names and members that the walk over the constructions of one body looks at. Ordinary bodies need a few
    // thousand
    internal const int ConstructionBudget = 1 << 16;

    /// <summary>
    /// Adds the members to <paramref name="uses"/>, which holds the uses that the body names or that C# runs for it.
    /// </summary>
    /// <param name="uses">The uses of the body so far.</param>
    /// <param name="calls">The calls of the body: a local function is no use of its own, but it can be generic.</param>
    /// <param name="compilation">The compilation of the body.</param>
    public static void AddTo(ImmutableArray<ManagedMemberUse>.Builder uses, ImmutableArray<CalleeSite>.Builder calls,
        Compilation compilation) =>
        AddTo(uses, calls, compilation, ConstructionBudget);

    /// <summary>As the other overload, with a budget that a test can choose.</summary>
    internal static void AddTo(ImmutableArray<ManagedMemberUse>.Builder uses, ImmutableArray<CalleeSite>.Builder calls,
        Compilation compilation, int budget)
    {
        var roots = ImmutableArray.CreateBuilder<(IMethodSymbol Callee, SyntaxNode Site)>();
        foreach (var call in calls)
        {
            if (call.Callee.MethodKind == MethodKind.LocalFunction)
            {
                roots.Add((call.Callee, call.Site));
            }
        }

        foreach (var use in uses)
        {
            roots.Add((use.Member, use.Site));
        }

        var own = uses.Count;
        if (new ConstructionWalk(uses, compilation, budget).TryAddOf(roots))
        {
            return;
        }

        uses.Count = own;
        var definitions = new DefinitionWalks(uses, compilation);
        foreach (var (callee, site) in roots)
        {
            definitions.AddOf(callee, site);
        }
    }

    private static ManagedMemberUse CreateUse(IMethodSymbol member, SyntaxNode site) =>
        new(member,
            StructTypeExpansion.NamesEndlessThroughInterfaces(member.ContainingType)
                ? ManagedMemberUseKind.Endless
                : ManagedMemberUseKind.Other,
            site);

    /// <summary>
    /// The names in <paramref name="type"/> as C# writes it, or any number from <paramref name="limit"/> on when there
    /// are at least that many.
    /// </summary>
    internal static int CountNames(ITypeSymbol type, int limit)
    {
        var count = 1;
        switch (type)
        {
            case IArrayTypeSymbol array:
                return count + CountNames(array.ElementType, limit - count);
            case IPointerTypeSymbol pointer:
                return count + CountNames(pointer.PointedAtType, limit - count);
            case IFunctionPointerTypeSymbol { Signature: var signature }:
                count += CountNames(signature.ReturnType, limit - count);
                for (var i = 0; i < signature.Parameters.Length && count <= limit; i++)
                {
                    count += CountNames(signature.Parameters[i].Type, limit - count);
                }

                return count;
            case INamedTypeSymbol named:
                for (var i = 0; i < named.TypeArguments.Length && count <= limit; i++)
                {
                    count += CountNames(named.TypeArguments[i], limit - count);
                }

                return named.ContainingType is { } containing && count <= limit
                    ? count + CountNames(containing, limit - count)
                    : count;
            case ITypeParameterSymbol or IDynamicTypeSymbol:
                return count;
            // [WHY] A kind that nobody counted could hide any length. The walk over the definitions needs no count
            default:
                return Math.Max(count, limit);
        }
    }

    // The symbols that are found at each site already
    private sealed class SymbolsBySite
    {
        private readonly Dictionary<SyntaxNode, HashSet<ISymbol>> _symbols = new();

        public static SymbolsBySite Of(ImmutableArray<ManagedMemberUse>.Builder uses)
        {
            var symbols = new SymbolsBySite();
            foreach (var use in uses)
            {
                symbols.At(use.Site).Add(use.Member);
            }

            return symbols;
        }

        public HashSet<ISymbol> At(SyntaxNode site)
        {
            if (!_symbols.TryGetValue(site, out var symbols))
            {
                symbols = new HashSet<ISymbol>(ConstructedSymbolComparer.Instance);
                _symbols.Add(site, symbols);
            }

            return symbols;
        }
    }

    private sealed class ConstructionWalk(ImmutableArray<ManagedMemberUse>.Builder uses, Compilation compilation,
        int budget)
    {
        // [WHY] A Sort has the interface of its key or comparer as a constraint, and its comparison is a use already
        private readonly SymbolsBySite _known = SymbolsBySite.Of(uses);

        // The types whose type arguments the walk has looked at: the members of one type lead to the same ones
        private readonly SymbolsBySite _walked = new();
        private int _left = budget;

        public bool TryAddOf(ImmutableArray<(IMethodSymbol Callee, SyntaxNode Site)>.Builder roots)
        {
            var own = uses.Count;
            foreach (var (callee, site) in roots)
            {
                if (!TryAddOfGeneric(callee, site) || !TryAddOfTypes(callee.ContainingType, site))
                {
                    return false;
                }
            }

            // The list grows while it is read: a member of a type argument can belong to a generic struct or interface
            // of its own. An Endless use is not followed, and every walk without an end reaches one
            for (var i = own; i < uses.Count; i++)
            {
                var (member, kind, site) = uses[i];
                if (kind != ManagedMemberUseKind.Endless &&
                    (!TryAddOfGeneric(member, site) ||
                     (_walked.At(site).Add(member.ContainingType) && !TryAddOfTypes(member.ContainingType, site))))
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryAddOfTypes(INamedTypeSymbol? type, SyntaxNode site)
        {
            for (var current = type; current is not null; current = current.ContainingType)
            {
                if (!TryAddOfGeneric(current, site))
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryAddOfGeneric(ISymbol generic, SyntaxNode site)
        {
            var known = _known.At(site);
            INamedTypeSymbol? counted = null;
            foreach (var member in HiddenMemberCalls.OfTypeArguments(generic, site, compilation))
            {
                // [WHY] Before anything else looks at the type: its hash code, a comparison, the search for an endless
                // row and the ID that finds the record of another assembly read every name in it
                if (!ReferenceEquals(member.ContainingType, counted))
                {
                    counted = member.ContainingType;
                    _left -= CountNames(counted, _left);
                }

                _left--;
                if (_left < 0)
                {
                    return false;
                }

                if (known.Add(member))
                {
                    uses.Add(CreateUse(member, site));
                }
            }

            return true;
        }
    }

    // One walk over the definitions for each callee, as the uses are reported at its site
    private sealed class DefinitionWalks(ImmutableArray<ManagedMemberUse>.Builder uses, Compilation compilation)
    {
        private readonly SymbolsBySite _known = SymbolsBySite.Of(uses);

        // [WHY] What a callee can run does not depend on the site, and a body can call it at many
        private readonly Dictionary<IMethodSymbol, ImmutableArray<ManagedMemberUse>> _found =
            new(ConstructedSymbolComparer.Instance);

        public void AddOf(IMethodSymbol callee, SyntaxNode site)
        {
            if (!_found.TryGetValue(callee, out var found))
            {
                found = new DefinitionWalk(site, compilation).Find(callee);
                _found.Add(callee, found);
            }

            var known = _known.At(site);
            foreach (var use in found)
            {
                if (known.Add(use.Member))
                {
                    uses.Add(use with { Site = site });
                }
            }
        }
    }

    // Which struct definitions each type parameter can stand for. A type C<P<T>> in the members or interfaces of a
    // reached type puts P into the parameter of C, and all that T stands for into the parameter of P. The walk ends: there
    // are finitely many pairs of a type parameter and a definition
    private sealed class DefinitionWalk(SyntaxNode site, Compilation compilation)
    {
        private readonly ImmutableArray<ManagedMemberUse>.Builder _uses =
            ImmutableArray.CreateBuilder<ManagedMemberUse>();

        private readonly HashSet<ISymbol> _known = new(ConstructedSymbolComparer.Instance);

        // The generic definitions that contain a reached member: only they run members of their type arguments
        private readonly HashSet<INamedTypeSymbol> _reached = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeParameterSymbol, HashSet<INamedTypeSymbol>> _structs =
            new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeParameterSymbol, HashSet<ITypeParameterSymbol>> _targets =
            new(SymbolEqualityComparer.Default);

        private readonly Queue<(ITypeParameterSymbol Parameter, INamedTypeSymbol Struct)> _pending = new();
        private readonly Queue<(ITypeParameterSymbol Parameter, INamedTypeSymbol Struct)> _runs = new();

        public ImmutableArray<ManagedMemberUse> Find(IMethodSymbol callee)
        {
            // The type arguments of the callee itself are written in the body, so its own members are exact
            foreach (var member in HiddenMemberCalls.OfTypeArguments(callee, site, compilation))
            {
                Add(member);
            }

            Follow(callee.ContainingType);
            Run();
            return _uses.ToImmutable();
        }

        private void Add(IMethodSymbol member)
        {
            if (!_known.Add(member))
            {
                return;
            }

            var use = CreateUse(member, site);
            _uses.Add(use);
            if (use.Kind != ManagedMemberUseKind.Endless)
            {
                Follow(member.ContainingType);
            }
        }

        // A member of the type is reached
        private void Follow(INamedTypeSymbol? type)
        {
            if (type is null)
            {
                return;
            }

            AddArgumentsOf(type);
            for (var current = type.OriginalDefinition; current is not null; current = current.ContainingType)
            {
                if (!_reached.Add(current))
                {
                    continue;
                }

                foreach (var parameter in current.TypeParameters)
                {
                    foreach (var argument in Get(_structs, parameter))
                    {
                        _runs.Enqueue((parameter, argument));
                    }
                }
            }
        }

        private void Run()
        {
            while (true)
            {
                if (_pending.Count > 0)
                {
                    var (parameter, argument) = _pending.Dequeue();
                    AddStruct(parameter, argument);
                }
                else if (_runs.Count > 0)
                {
                    var (parameter, argument) = _runs.Dequeue();
                    foreach (var member in HiddenMemberCalls.OfTypeArgument(parameter, argument, site, compilation))
                    {
                        Add(member);
                    }
                }
                else
                {
                    return;
                }
            }
        }

        private void AddStruct(ITypeParameterSymbol parameter, INamedTypeSymbol argument)
        {
            if (!Get(_structs, parameter).Add(argument))
            {
                return;
            }

            if (parameter.DeclaringType is { } owner && _reached.Contains(owner))
            {
                _runs.Enqueue((parameter, argument));
            }

            foreach (var target in Get(_targets, parameter))
            {
                _pending.Enqueue((target, argument));
            }
        }

        private void AddArgumentsOf(INamedTypeSymbol type)
        {
            for (var current = type; current is not null; current = current.ContainingType)
            {
                for (var i = 0; i < current.TypeArguments.Length; i++)
                {
                    AddArgument(current.OriginalDefinition.TypeParameters[i], current.TypeArguments[i]);
                }
            }
        }

        // As the walk over the constructions: only a struct has members to run, and T? stands for its T
        private void AddArgument(ITypeParameterSymbol parameter, ITypeSymbol argument)
        {
            switch (HiddenMemberCalls.WithoutNullable(argument))
            {
                case ITypeParameterSymbol source:
                    if (Get(_targets, source).Add(parameter))
                    {
                        foreach (var inSource in Get(_structs, source))
                        {
                            _pending.Enqueue((parameter, inSource));
                        }
                    }

                    break;
                case INamedTypeSymbol { TypeKind: TypeKind.Struct } named:
                    _pending.Enqueue((parameter, named.OriginalDefinition));
                    AddArgumentsOf(named);
                    break;
            }
        }

        private static HashSet<TSymbol> Get<TSymbol>(Dictionary<ITypeParameterSymbol, HashSet<TSymbol>> sets,
            ITypeParameterSymbol parameter)
            where TSymbol : class, ISymbol
        {
            if (!sets.TryGetValue(parameter, out var set))
            {
                set = new HashSet<TSymbol>(SymbolEqualityComparer.Default);
                sets.Add(parameter, set);
            }

            return set;
        }
    }
}
