namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Which ref structs the frame of a CPU state machine keeps across a split: one whose fields hold only values, so that a
/// copy of its bytes is the value.
/// </summary>
/// <remarks>
/// [WHY] The native frame has a member of the type itself. A class cannot have a field of a ref struct (CS8345), so the
/// managed frame keeps its bytes (<c>ManagedHeldStruct&lt;T&gt;</c>), where neither a <c>ref</c> field nor an array could
/// stay: the garbage collector does not see them. Only a temporary that a lowering pass made is kept so; a variable that
/// the user declares is CURI0039's. CURI0062 reads the same rule.
/// </remarks>
internal static class FrameHeldRefStructs
{
    /// <summary>Whether the frame can keep a value of the ref struct <paramref name="type"/>.</summary>
    public static bool CanHold(ITypeSymbol? type) =>
        type is INamedTypeSymbol { IsRefLikeType: true, IsUnmanagedType: true } && !type.IsSharedMemoryType();

    /// <summary>
    /// Marks <paramref name="node"/>, the declarator or a use of a temporary of <paramref name="type"/>, when the frame
    /// keeps it so (<see cref="IsHeld"/>).
    /// </summary>
    public static T Mark<T>(T node, ITypeSymbol? type) where T : SyntaxNode =>
        CanHold(type)
            ? node.WithAdditionalAnnotations(new SyntaxAnnotation(LoweringAnnotations.HeldRefStructAnnotationKind))
            : node;

    /// <summary>Whether <paramref name="node"/> is the declarator or a use of such a temporary.</summary>
    public static bool IsHeld(SyntaxNode node) => node.HasAnnotations(LoweringAnnotations.HeldRefStructAnnotationKind);
}
