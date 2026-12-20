namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>The decision of <see cref="ManagedSelfMemberUses.Decide"/> for one use of a member of the struct of a managed copy.</summary>
/// <param name="Form">How the copy writes the use.</param>
/// <param name="Reason">Why the copy cannot be written, as the end of a sentence that starts with "it", for <see cref="FormKind.Obstacle"/>.</param>
internal readonly record struct ManagedSelfMemberUse(ManagedSelfMemberUse.FormKind Form, string? Reason)
{
    /// <summary>How the managed copy of a struct member writes one use of a member of its own struct.</summary>
    public enum FormKind
    {
        /// <summary>By its name, as the user wrote it (qualified, and read through the reference to the struct).</summary>
        Direct,

        /// <summary>Through a stub of <see cref="ManagedAccessorSet"/>, for a field or an auto-property that the holder cannot name.</summary>
        Stub,

        /// <summary>The copy cannot spell the use as C# does: the struct has no copy (CURI0134).</summary>
        Obstacle
    }

    /// <summary>The use is written by its name.</summary>
    public static ManagedSelfMemberUse Direct => new(FormKind.Direct, null);

    /// <summary>The use is written through a stub.</summary>
    public static ManagedSelfMemberUse Stub => new(FormKind.Stub, null);

    /// <summary>The use cannot be written.</summary>
    public static ManagedSelfMemberUse Obstacle(string reason) => new(FormKind.Obstacle, reason);
}
