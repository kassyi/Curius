namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Whether the caller of a kernel can see an array that the kernel assigned to a <c>T[]</c> field of a struct, or one
/// that a struct argument holds and the kernel assigned to a <c>ref</c> / <c>out</c> array parameter: only then do its
/// launchers record the arrays of the launch and resolve such an assignment against them (<see cref="HeldArrayWriteBack"/>).
/// The CPU launcher also needs the record to give the holders of one array of converted elements one shadow, so a kernel
/// that has two such holders counts as well.
/// </summary>
/// <remarks>
/// The decision reads the parameter types only, never the kernel's body: a body analysis misses writes through an
/// element (<c>pairs[0].Items = x</c>) and writes inside device functions. A launch of any other kernel is the launch
/// the kernel had before held arrays were resolved, and its struct methods are those overloads.
/// </remarks>
internal static class HeldArrayGate
{
    /// <summary>
    /// Whether a parameter of <paramref name="kernel"/> lets the caller see an array the kernel assigned, or its arguments
    /// can hold one memory of converted elements twice:
    /// <list type="bullet">
    /// <item>a <c>ref</c> / <c>out</c> struct, or <c>Nullable</c> of one, that holds a <c>T[]</c> or a view
    /// (<c>Memory&lt;T&gt;</c>, <c>ReadOnlyMemory&lt;T&gt;</c>, <c>ArraySegment&lt;T&gt;</c>, <c>ImmutableArray&lt;T&gt;</c>) at
    /// any depth of struct fields;</item>
    /// <item>an array-like parameter whose elements are structs that hold arrays or views (the caller shares the elements).
    /// The elements of a read-only one (<c>ReadOnlySpan</c>, <c>ReadOnlyMemory</c>, <c>ImmutableArray</c>) count only when
    /// the arrays that they hold have such elements;</item>
    /// <item>a struct of any ref kind that holds such an array of elements that hold arrays (the caller shares the
    /// elements);</item>
    /// <item>a <c>ref</c> / <c>out</c> array-like parameter whose element type is that of a <c>T[]</c> that another
    /// parameter holds, which the kernel may assign to it;</item>
    /// <item>a struct of any ref kind that holds an array or a view of elements that the CPU launcher converts, beside
    /// another field or parameter of that element type (<see cref="HeldElementWalk"/>): in C# the two may be one memory,
    /// so the kernel must see one shadow for both;</item>
    /// <item>a struct that holds arrays or views, beside an argument that may be a part of one memory with them (a slice, an
    /// argument passed by reference, a held view), when the CPU launcher converts the elements of either: the group of the
    /// two has one buffer, which <c>Marshal_</c> finds in the same record.</item>
    /// </list>
    /// The result is not one of them: a launchable result type is unmanaged and holds no array.
    /// </summary>
    public static bool Resolves(IMethodSymbol kernel)
    {
        var walk = new Walk();
        foreach (var parameter in kernel.Parameters)
        {
            var type = parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type;
            var isReference = parameter.RefKind is RefKind.Ref or RefKind.Out;
            if ((isReference && walk.HoldsArray(type, null, ofHolders: false, includeViews: true)) ||
                IsArrayOfHolders(type, walk) ||
                walk.HoldsArray(type, null, ofHolders: true, includeViews: true) ||
                (isReference && type.TryGetArrayLikeElementType(out var element) &&
                 AnotherHolds(kernel, parameter, element, walk)))
            {
                return true;
            }
        }

        return MayShareConvertedMemory(kernel) || MayOverlapConvertedPart(kernel);
    }

    /// <summary>
    /// Whether a parameter of the kernel other than <paramref name="arrayParameter"/> may hold a <c>T[]</c> of
    /// <paramref name="element"/>, in a struct field at any depth or in the elements of an array-like parameter or field:
    /// the arguments whose marshaling may meet the array <paramref name="arrayParameter"/> passes.
    /// </summary>
    public static bool IsHeldByAnother(IParameterSymbol arrayParameter, ITypeSymbol element) =>
        arrayParameter.ContainingSymbol is IMethodSymbol kernel &&
        AnotherHolds(kernel, arrayParameter, element, new Walk());

    // An array-like type whose elements are structs that hold a T[] or a view at any depth of struct fields and that the
    // kernel can write (not ReadOnlySpan, ReadOnlyMemory or ImmutableArray), or whose elements hold an array-like field
    // whose elements do. The caller shares the elements, so the kernel may clear or assign one (h[0] = default) after it
    // wrote through its view. Only the element's form decides, not the other parameters
    private static bool IsArrayOfHolders(ITypeSymbol type, Walk walk) =>
        type.TryGetArrayLikeElementType(out var element) &&
        ((!InParameterAliasing.IsReadOnlyContainer(type) &&
          walk.HoldsArray(element, null, ofHolders: false, includeViews: true)) ||
         walk.HoldsArray(element, null, ofHolders: true, includeViews: true));

    // Whether a parameter other than the array parameter holds a T[] of its element type, in a struct field at any depth
    // or in the elements of an array-like parameter or field
    private static bool AnotherHolds(IMethodSymbol kernel, IParameterSymbol arrayParameter, ITypeSymbol element,
        Walk walk)
    {
        foreach (var other in kernel.Parameters)
        {
            if (other.Ordinal == arrayParameter.Ordinal)
            {
                continue;
            }

            var type = other.Type.UnwrapNullableArrayLike() ?? other.Type;
            if (type.TryGetArrayLikeElementType(out var otherElement))
            {
                type = otherElement;
            }

            if (walk.HoldsArray(type, element, ofHolders: false))
            {
                return true;
            }
        }

        return false;
    }

    // Whether an element type that the CPU launcher converts and that a struct argument holds in an array-like field is
    // held again by another field or parameter, or is the element of an array-like parameter or the type of a parameter
    // passed by reference (one element of an array). A read-only view counts: it must see what the kernel writes through
    // the other holder
    private static bool MayShareConvertedMemory(IMethodSymbol kernel)
    {
        var held = new HashSet<ITypeSymbol>(RuntimeTypeComparer.Instance);
        foreach (var parameter in kernel.Parameters)
        {
            var walk = HeldElementWalk.Of(parameter.Type);
            if (walk.IsCut)
            {
                return true;
            }

            foreach (var element in walk.Elements)
            {
                if (KernelParameterShape.IsConverted(element.Key, HostDialects.Cpu) &&
                    ((element.Value & HeldElementTraits.Repeated) != 0 || !held.Add(element.Key)))
                {
                    return true;
                }
            }
        }

        foreach (var parameter in kernel.Parameters)
        {
            var type = parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type;
            if (type.TryGetArrayLikeElementType(out var element)
                    ? held.Contains(element)
                    : parameter.RefKind != RefKind.None && held.Contains(type))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the CPU launcher of the kernel may have a group with converted elements and a held array or view in it: one
    // that a struct argument holds, beside an argument or another held one that may be a part of the same memory
    private static bool MayOverlapConvertedPart(IMethodSymbol kernel)
    {
        var held = new List<MemoryPart>();
        var all = new List<MemoryPart>();
        foreach (var parameter in kernel.Parameters)
        {
            var type = parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type;
            if (type.TryGetArrayLikeElementType(out var element))
            {
                all.Add(MemoryPart.Of(element, isWholeArray: type is IArrayTypeSymbol));
            }
            else if (parameter.RefKind != RefKind.None)
            {
                all.Add(MemoryPart.Of(type, isWholeArray: false));
            }

            // An out struct is cleared before the kernel reads it, so it holds nothing
            if (parameter.RefKind == RefKind.Out)
            {
                continue;
            }

            foreach (var entry in HeldElementWalk.Of(parameter.Type).ViewsByElement)
            {
                held.Add(MemoryPart.Of(entry.Key, isWholeArray: !entry.Value));
            }
        }

        all.AddRange(held);
        foreach (var one in held)
        {
            foreach (var other in all)
            {
                if ((one.IsConverted || other.IsConverted) && one.MayOverlap(other))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The memory of an argument or of a held array or view, by its element type
    private readonly record struct MemoryPart(bool IsWholeArray, bool IsConverted, bool HoldsReferences)
    {
        public static MemoryPart Of(ITypeSymbol element, bool isWholeArray) =>
            new(isWholeArray, KernelParameterShape.IsConverted(element, HostDialects.Cpu), !element.IsUnmanagedType);

        // [WHY] Two whole arrays are one memory only when they are one array, which MayShareConvertedMemory decides by the
        // element type. Memory with a reference in it never lies in an array of elements without one, so a struct
        // passed by reference is no part of the int[] that it holds
        public bool MayOverlap(in MemoryPart other) =>
            IsWholeArray
                ? !other.IsWholeArray && (HoldsReferences || !other.HoldsReferences)
                : !other.IsWholeArray || other.HoldsReferences || !HoldsReferences;
    }

    // [WHY] Each query visits a struct type once per ofHolders value: a struct that holds itself (CS0523, which the IDE
    // compiles while it is typed) ends there, and one that holds a type several times, at several depths, costs no more
    // than once. A type met again either is still being walked, whose walk finds what this visit would, or was walked
    // and held nothing. A generic struct that holds itself with other type arguments (S<T> holding S<S<T>>) is a new
    // type at each depth, which the depth bound ends; the bound answers true, as a type it cut off may hold an array
    // (resolving costs time only, missing a holder loses the caller's array).
    private sealed class Walk
    {
        private const int MaxDepth = 16;

        private readonly HashSet<ITypeSymbol> _plain = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> _ofHolders = new(SymbolEqualityComparer.Default);

        // Whether the user struct type (or Nullable of one) holds, in a field at any depth of struct fields, a T[] (whose
        // element is element when given), or with ofHolders an array-like field whose elements hold a T[]; with an
        // element, the elements of an array-like field are walked as well (the array the kernel assigns may be held
        // there). Without ofHolders only a T[] field matches, not a view field (Memory<T>, ArraySegment<T>); for the
        // element query (IsHeldByAnother) that is because a view's marshaling makes a copy of its own on the CPU and
        // the device (ArrayViewFieldEmitter) instead of looking up the launch's arrays, so pinning the argument early
        // would not let it share the argument's shadow. With ofHolders, a view whose elements hold a T[]
        // (Memory<Holder>) still counts, and the element query still walks the elements of a view
        // With includeViews (the question whether a ref / out struct needs its launch's arrays to give the
        // caller what the kernel wrote through it), a view field counts as held as well: the view's data is
        // recorded before the launch, as the kernel may clear or reassign the struct that holds it
        public bool HoldsArray(ITypeSymbol type, ITypeSymbol? element, bool ofHolders, bool includeViews = false)
        {
            _plain.Clear();
            _ofHolders.Clear();
            return Holds(type, element, ofHolders, includeViews, 0);
        }

        private bool Holds(ITypeSymbol type, ITypeSymbol? element, bool ofHolders, bool includeViews, int depth)
        {
            if (depth > MaxDepth)
            {
                return true;
            }

            if (type.UnwrapNullable() is not INamedTypeSymbol { TypeKind: TypeKind.Struct } named ||
                !TypeLayoutCalculator.IsUserStruct(named) ||
                !(ofHolders ? _ofHolders : _plain).Add(named))
            {
                return false;
            }

            foreach (var member in StructAbiMembers.Get(named))
            {
                var memberType = member.Type.UnwrapNullableArrayLike() ?? member.Type;
                if (memberType.TryGetArrayLikeElementType(out var memberElement))
                {
                    if (ofHolders
                            ? HoldsHolders(memberType, memberElement, includeViews, depth + 1)
                            : memberType is IArrayTypeSymbol &&
                              (element is null || RuntimeTypeComparer.Instance.Equals(memberElement, element)))
                    {
                        return true;
                    }

                    if (includeViews && !ofHolders && element is null && memberType is not IArrayTypeSymbol)
                    {
                        return true;
                    }

                    if (element is not null &&
                        Holds(memberElement, element, ofHolders: false, includeViews: false, depth + 1))
                    {
                        return true;
                    }

                    continue;
                }

                if (Holds(memberType, element, ofHolders, includeViews, depth + 1))
                {
                    return true;
                }
            }

            return false;
        }

        // Whether the elements of an array-like field can hold an array that the kernel replaced: the kernel writes them, and
        // they hold a T[] or a view, or they are read only and hold an array of such elements
        private bool HoldsHolders(ITypeSymbol container, ITypeSymbol element, bool includeViews, int depth) =>
            Holds(element, null, InParameterAliasing.IsReadOnlyContainer(container), includeViews, depth);
    }
}
