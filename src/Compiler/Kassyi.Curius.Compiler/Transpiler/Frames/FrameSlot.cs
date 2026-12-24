namespace Kassyi.Curius.Compiler.Transpiler.Frames;

/// <summary>A hoisted local of a CPU state machine, decided before the frame is written.</summary>
/// <param name="Kind">Where it is kept.</param>
/// <param name="Type">Its type (<see cref="HoistedFieldTypeResolver.Resolve"/>).</param>
/// <param name="Name">
/// Its name as the writer spells it: the C++ name on the native path, the field or local name on the managed path.
/// </param>
/// <param name="ElementType">
/// The element type of a <see cref="FrameSlotKind.RedeclaredStack"/> or <see cref="FrameSlotKind.StackStorage"/> slot,
/// otherwise null.
/// </param>
/// <param name="Length">
/// The element count of a <see cref="FrameSlotKind.RedeclaredStack"/> or <see cref="FrameSlotKind.StackStorage"/> slot,
/// otherwise 0.
/// </param>
/// <param name="UnsupportedLocation">
/// Where a <see cref="FrameSlotKind.Unsupported"/> slot is reported, otherwise null.
/// </param>
/// <param name="Managed">How the managed writer spells it; null on the native path.</param>
/// <param name="StorageKey">
/// The value that a <see cref="FrameSlotKind.StackStorage"/> slot of the native frame holds the elements of; null for the
/// block of a declared local and for the other kinds.
/// </param>
/// <param name="FrameStorage">
/// The name of the <see cref="FrameSlotKind.StackStorage"/> slot that holds the elements of a native
/// <see cref="FrameSlotKind.RedeclaredStack"/> slot, or null when they are declared again on every resume.
/// </param>
internal sealed record FrameSlot(
    FrameSlotKind Kind,
    ITypeSymbol Type,
    string Name,
    ITypeSymbol? ElementType,
    int Length,
    Location? UnsupportedLocation,
    ManagedSlotSpelling? Managed,
    StackStorageKey? StorageKey = null,
    string? FrameStorage = null);
