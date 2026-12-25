namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Which <c>ref struct</c> locals the CPU state machine can keep in the frame of the thread, as raw memory of the same
/// size, when a pointer may hold their address across a split.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] C# keeps a local until the method returns, so a pointer to it stays valid across a barrier. The state function
/// returns at every split: a ref struct that it declares again on every resume is gone, and the pointer reads the
/// stack of whichever thread ran last. A ref struct cannot be a field of the managed frame, but the frame can hold its
/// bytes and each access reads them through a pointer, as long as no byte of it is a reference that the GC must see.
/// </para>
/// <para>
/// The answer is "no" unless every field is known to hold only values: a field that is a reference, a <c>ref</c> field,
/// a span or a struct of another assembly (whose private fields Roslyn may not show, so that its size is not known) is
/// "no". The analyzer reports a pointer into such a local that is live across a split (CURI0041), which keeps the kernel
/// on the stack forms; the generator places every "yes" in the frame. Both ask <see cref="TryGetStorage"/>.
/// </para>
/// </remarks>
internal static class FrameRefStructs
{
    // A struct nested deeper than this is "no": the walk has to end on a struct that holds itself through a pointer
    private const int MaxDepth = 32;

    // A larger struct stays on the stack forms: the managed launcher keeps the frames in an array, and the CLR cannot
    // create an array of a struct of 64 KB or more
    private const int MaxBytes = 4096;

    /// <summary>
    /// Whether the frame can keep a local of <paramref name="type"/>, a ref struct, as raw memory: one array of
    /// <paramref name="length"/> unsigned elements of <paramref name="elementSize"/> bytes each, which has the size and
    /// the alignment of the type.
    /// </summary>
    /// <param name="type">The type of the local.</param>
    /// <param name="elementSize">1, 2, 4 or 8: the alignment of the type.</param>
    /// <param name="length">The number of elements, at least 1.</param>
    public static bool TryGetStorage(ITypeSymbol type, out int elementSize, out int length)
    {
        elementSize = 0;
        length = 0;
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Struct, IsRefLikeType: true } named ||
            !HoldsOnlyValues(named, 0) ||
            !HostLayoutCalculator.TryGetHostLayout(named, out var layout) ||
            layout.Alignment is not (1 or 2 or 4 or 8) ||
            layout.Size is <= 0 or > MaxBytes)
        {
            return false;
        }

        elementSize = layout.Alignment;
        length = (layout.Size + elementSize - 1) / elementSize;
        return true;
    }

    // Every instance field of a struct declared in this compilation holds a value (no reference, no ref field)
    private static bool HoldsOnlyValues(INamedTypeSymbol type, int depth)
    {
        if (depth > MaxDepth || !IsInSource(type) || type.IsSpanOrReadOnlySpan() || type.IsSharedMemoryType())
        {
            return false;
        }

        foreach (var member in type.GetMembers())
        {
            if (member is not IFieldSymbol { IsStatic: false } field || field.IsConst)
            {
                continue;
            }

            // A fixed-size buffer holds elements of a primitive type (CS1663)
            if (field.RefKind != RefKind.None || (!field.IsFixedSizeBuffer && !IsValue(field.Type, depth + 1)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValue(ITypeSymbol type, int depth) =>
        type switch
        {
            IPointerTypeSymbol or IFunctionPointerTypeSymbol => true,
            INamedTypeSymbol { TypeKind: TypeKind.Enum } => true,
            // The range holds decimal, whose fields a reference assembly hides, and string, a reference
            { SpecialType: >= SpecialType.System_Boolean and <= SpecialType.System_UIntPtr } and
                not { SpecialType: SpecialType.System_Decimal or SpecialType.System_String } => true,
            INamedTypeSymbol { TypeKind: TypeKind.Struct } named => HoldsOnlyValues(named, depth),
            _ => false
        };

    private static bool IsInSource(INamedTypeSymbol type) =>
        type.OriginalDefinition.Locations
            .AsStackEnumerable()
            .Any(static location => location.IsInSource);
}
