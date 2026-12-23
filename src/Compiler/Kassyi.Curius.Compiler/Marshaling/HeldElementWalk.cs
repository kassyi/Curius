namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// The element types that the structs of one parameter hold in array-like fields and that a launcher converts, and how
/// they are held. <see cref="HeldArrayGate"/> and <see cref="LaunchAliasPlan"/> both decide by it whether two holders
/// may be one memory.
/// </summary>
internal sealed class HeldElementWalk
{
    private const int MaxDepth = 16;

    private readonly Dictionary<ITypeSymbol, HeldElementTraits> _elements = new(RuntimeTypeComparer.Instance);

    // The structs walked, and whether the walk took them as held several times
    private readonly Dictionary<ITypeSymbol, bool> _structs = new(RuntimeTypeComparer.Instance);

    private HeldElementWalk()
    {
    }

    /// <summary>The held element types that the launcher of either dialect converts.</summary>
    public IReadOnlyDictionary<ITypeSymbol, HeldElementTraits> Elements => _elements;

    /// <summary>Whether the depth bound ended the walk, so that the parameter may hold anything.</summary>
    public bool IsCut { get; private set; }

    /// <summary>Walks a parameter of type <paramref name="parameterType"/>.</summary>
    public static HeldElementWalk Of(ITypeSymbol parameterType)
    {
        var walk = new HeldElementWalk();
        var type = parameterType.UnwrapNullableArrayLike() ?? parameterType;
        var isArray = type.TryGetArrayLikeElementType(out var element);
        walk.Visit(isArray ? element : type, isRepeated: isArray, 0);
        return walk;
    }

    // [WHY] A struct is walked at most twice: as held once, and, when it is met again, as held several times, which
    // marks every element below it. That also ends the walk of a struct that holds itself
    private void Visit(ITypeSymbol? type, bool isRepeated, int depth)
    {
        if (type?.UnwrapNullable() is not INamedTypeSymbol { TypeKind: TypeKind.Struct } named ||
            !TypeLayoutCalculator.IsUserStruct(named))
        {
            return;
        }

        if (depth > MaxDepth)
        {
            IsCut = true;
            return;
        }

        if (_structs.TryGetValue(named, out var wasRepeated))
        {
            if (wasRepeated)
            {
                return;
            }

            isRepeated = true;
        }

        _structs[named] = isRepeated;
        foreach (var member in StructAbiMembers.Get(named))
        {
            var isMemberRepeated = isRepeated || member.Kind == StructAbiMemberKind.InlineArrayElement;
            var memberType = member.Type.UnwrapNullableArrayLike() ?? member.Type;
            if (!memberType.TryGetArrayLikeElementType(out var element))
            {
                Visit(memberType, isMemberRepeated, depth + 1);
                continue;
            }

            AddElement(memberType, element, isMemberRepeated);
            Visit(element, isRepeated: true, depth + 1);
        }
    }

    private void AddElement(ITypeSymbol container, ITypeSymbol element, bool isRepeated)
    {
        if (!KernelParameterShape.IsConverted(element, HostDialects.Cuda) &&
            !KernelParameterShape.IsConverted(element, HostDialects.Cpu))
        {
            return;
        }

        var isHeldAlready = _elements.TryGetValue(element, out var traits);
        traits |= isHeldAlready || isRepeated ? HeldElementTraits.Repeated : HeldElementTraits.None;
        traits |= container is IArrayTypeSymbol ? HeldElementTraits.None : HeldElementTraits.View;
        traits |= InParameterAliasing.IsReadOnlyContainer(container)
            ? HeldElementTraits.ReadOnlyView
            : HeldElementTraits.None;
        _elements[element] = traits;
    }
}
