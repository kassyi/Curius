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
/// </remarks>
internal static class TypeArgumentMembers
{
    // The names in all the constructions that the walk of one body looks at. Ordinary bodies need a few thousand
    private const int ConstructionBudget = 1 << 16;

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

    private sealed class ConstructionWalk(ImmutableArray<ManagedMemberUse>.Builder uses, Compilation compilation,
        int budget)
    {
        // The members found at a site, and the types that contain them
        private readonly Dictionary<SyntaxNode, HashSet<ISymbol>> _known = new();
        private int _left = budget;

        public bool TryAddOf(ImmutableArray<(IMethodSymbol Callee, SyntaxNode Site)>.Builder roots)
        {
            // [WHY] A Sort has the interface of its key or comparer as a constraint, and its comparison is a use already
            foreach (var use in uses)
            {
                KnownAt(use.Site).Add(use.Member);
            }

            var own = uses.Count;
            foreach (var (callee, site) in roots)
            {
                if (!TryAddOf(callee, site))
                {
                    return false;
                }
            }

            // The list grows while it is read: a member of a type argument can belong to a generic struct or interface of
            // its own. An Endless use is not followed, and every walk without an end reaches one
            for (var i = own; i < uses.Count; i++)
            {
                if (uses[i].Kind != ManagedMemberUseKind.Endless && !TryAddOf(uses[i].Member, uses[i].Site))
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryAddOf(IMethodSymbol callee, SyntaxNode site)
        {
            if (!TryAddOfGeneric(callee, site))
            {
                return false;
            }

            for (var type = callee.ContainingType; type is not null; type = type.ContainingType)
            {
                if (!TryAddOfGeneric(type, site))
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryAddOfGeneric(ISymbol generic, SyntaxNode site)
        {
            var known = KnownAt(site);
            foreach (var member in HiddenMemberCalls.OfTypeArguments(generic, site, compilation))
            {
                // [WHY] Before anything else looks at the type: its hash code, a comparison, the search for an endless row and
                // the ID that finds the record of another assembly read every name in it
                var type = member.ContainingType;
                var names = CountNames(type, _left);
                if (names > _left)
                {
                    return false;
                }

                if (known.Add(type))
                {
                    _left -= names;
                }

                if (known.Add(member))
                {
                    uses.Add(CreateUse(member, site));
                }
            }

            return true;
        }

        private HashSet<ISymbol> KnownAt(SyntaxNode site)
        {
            if (!_known.TryGetValue(site, out var known))
            {
                known = new HashSet<ISymbol>(ConstructedSymbolComparer.Instance);
                _known.Add(site, known);
            }

            return known;
        }

        // The names in the type as C# writes it, or more than <limit> when there are more
        private static int CountNames(INamedTypeSymbol type, int limit)
        {
            var count = 0;
            for (var current = type; current is not null && count <= limit; current = current.ContainingType)
            {
                count++;
                foreach (var argument in current.TypeArguments)
                {
                    if (count > limit)
                    {
                        break;
                    }

                    count += argument is INamedTypeSymbol named ? CountNames(named, limit - count) : 1;
                }
            }

            return count;
        }
    }

    // One walk over the definitions for each callee, as the uses are reported at its site
    private sealed class DefinitionWalks(ImmutableArray<ManagedMemberUse>.Builder uses, Compilation compilation)
    {
        private readonly Dictionary<SyntaxNode, HashSet<ISymbol>> _known = new();

        public void AddOf(IMethodSymbol callee, SyntaxNode site)
        {
            if (!_known.TryGetValue(site, out var known))
            {
                known = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
                foreach (var use in uses)
                {
                    if (use.Site == site)
                    {
                        known.Add(use.Member);
                    }
                }

                _known.Add(site, known);
            }

            var walk = new DefinitionWalk(uses, known, site, compilation);
            // The type arguments of the callee itself are written in the body, so its own members are exact
            foreach (var member in HiddenMemberCalls.OfTypeArguments(callee, site, compilation))
            {
                walk.Add(member);
            }

            walk.Follow(callee.ContainingType);
            walk.Run();
        }
    }

    // Which struct definitions each type parameter can stand for. A type C<P<T>> in the members or interfaces of a
    // reached type puts P into the parameter of C, and all that T stands for into the parameter of P. The walk ends: there
    // are finitely many pairs of a type parameter and a definition
    private sealed class DefinitionWalk(ImmutableArray<ManagedMemberUse>.Builder uses, HashSet<ISymbol> known,
        SyntaxNode site, Compilation compilation)
    {
        // The generic definitions that contain a reached member: only they run members of their type arguments
        private readonly HashSet<INamedTypeSymbol> _reached = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeParameterSymbol, HashSet<INamedTypeSymbol>> _structs =
            new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeParameterSymbol, HashSet<ITypeParameterSymbol>> _targets =
            new(SymbolEqualityComparer.Default);

        private readonly Queue<(ITypeParameterSymbol Parameter, INamedTypeSymbol Struct)> _pending = new();
        private readonly Queue<(ITypeParameterSymbol Parameter, INamedTypeSymbol Struct)> _runs = new();

        public void Add(IMethodSymbol member)
        {
            var use = CreateUse(member, site);
            if (known.Add(member))
            {
                uses.Add(use);
            }

            if (use.Kind != ManagedMemberUseKind.Endless)
            {
                Follow(member.ContainingType);
            }
        }

        /// <summary>A member of <paramref name="type"/> is reached.</summary>
        public void Follow(INamedTypeSymbol? type)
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

        public void Run()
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
