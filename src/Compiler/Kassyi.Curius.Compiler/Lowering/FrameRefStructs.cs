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
/// That is exactly an unmanaged type of C#, for which <c>sizeof</c> gives the size: neither the size nor the layout has
/// to be known here. The analyzer reports a pointer into any other ref struct local that is live across a split
/// (CURI0041), which keeps the kernel on the stack forms. Both ask <see cref="CanKeep"/>.
/// </para>
/// </remarks>
internal static class FrameRefStructs
{
    // The walk has to end on a struct that holds itself, which does not compile (CS0523)
    private const int MaxDepth = 32;

    /// <summary>Whether <paramref name="type"/> is a ref struct whose bytes the frame can keep.</summary>
    public static bool CanKeep(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Struct, IsRefLikeType: true, IsUnmanagedType: true } named &&
        !HoldsSharedMemory(named, 0);

    /// <summary>
    /// The array that has the size and the alignment of <paramref name="type"/>, a ref struct that the frame keeps:
    /// <paramref name="length"/> unsigned elements of <paramref name="elementSize"/> bytes. False when the layout is not
    /// known here (a field of a type of another assembly, <c>LayoutKind.Auto</c>).
    /// </summary>
    /// <param name="type">The type of the local.</param>
    /// <param name="elementSize">1, 2, 4 or 8: the alignment of the type.</param>
    /// <param name="length">The number of elements, at least 1.</param>
    public static bool TryGetInlineStorage(ITypeSymbol type, out int elementSize, out int length)
    {
        elementSize = 0;
        length = 0;
        if (!HostLayoutCalculator.TryGetHostLayout(type, out var layout) ||
            layout.Alignment is not (1 or 2 or 4 or 8) ||
            layout.Size <= 0)
        {
            return false;
        }

        elementSize = layout.Alignment;
        length = (layout.Size + elementSize - 1) / elementSize;
        return true;
    }

    // A SharedMemory<T> is declared again in every state (ResumeLocalKind.Initialized), so a copy of it is not kept
    private static bool HoldsSharedMemory(INamedTypeSymbol type, int depth)
    {
        if (depth > MaxDepth || type.IsSharedMemoryType())
        {
            return true;
        }

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false, Type: INamedTypeSymbol { IsRefLikeType: true } field } &&
                HoldsSharedMemory(field, depth + 1))
            {
                return true;
            }
        }

        return false;
    }
}
