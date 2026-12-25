namespace Kassyi.Curius.Compiler.Transpiler.Frames;

/// <summary>Where a hoisted local of a CPU state machine is kept between two resumes.</summary>
internal enum FrameSlotKind
{
    /// <summary>A field of the frame.</summary>
    Field,

    /// <summary>
    /// Not in the frame: declared again before the state switch on every resume, with a default value.
    /// </summary>
    Redeclared,

    /// <summary>
    /// Not in the frame: a stackalloc of a constant length, whose memory is declared again before the state switch
    /// (<see cref="FrameSlot.ElementType"/>, <see cref="FrameSlot.Length"/>).
    /// </summary>
    RedeclaredStack,

    /// <summary>
    /// A <c>SharedMemory&lt;T&gt;</c>: a field of the native frame, where the launcher places it; declared again on
    /// every resume in managed code, which finds its region by its site key.
    /// </summary>
    SharedMemory,

    /// <summary>A stackalloc whose length is not a constant: reported (CURI0003) by the native writer.</summary>
    Unsupported,

    /// <summary>
    /// A <c>ref</c> local: a field of the native frame (which holds a copy of the target); no member of the managed
    /// frame, whose state machine only throws.
    /// </summary>
    HeldRef,

    /// <summary>
    /// The elements of an array value that the native state machine creates (a collection expression, a
    /// <c>stackalloc</c>, an array creation outside a declaration): an array member of the native frame, which outlives
    /// the state that fills it (<see cref="FrameSlot.StorageKey"/>, <see cref="FrameSlot.ElementType"/>,
    /// <see cref="FrameSlot.Length"/>), which follows the hoisted locals. Also the <c>stackalloc</c> block of a declared
    /// local that a later state may read (<see cref="StackBlockPlan"/>), on both paths; it follows its local.
    /// </summary>
    StackStorage,

    /// <summary>
    /// A ref struct local whose address may be held (<see cref="StackBlockPlan.RefStructs"/>), in the managed frame:
    /// an array of unsigned elements of its size and alignment (<see cref="FrameSlot.ElementType"/>,
    /// <see cref="FrameSlot.Length"/>), which every access reads through a pointer to the ref struct
    /// (<see cref="FrameSlot.Type"/>). The native frame holds such a local as a <see cref="Field"/>.
    /// </summary>
    RefStructStorage,

    /// <summary>
    /// A <see cref="StackStorage"/> block or a <see cref="RefStructStorage"/> local that the managed frame does not keep in
    /// place, because it is large or C# has no field for it: a pinned array of bytes in a field of the frame, created
    /// when it is first bound (<see cref="FrameSlot.Length"/> elements of <see cref="FrameSlot.ElementType"/>, whose
    /// size <c>sizeof</c> gives). For a ref struct local, <see cref="FrameSlot.Type"/> is the ref struct, which every
    /// access reads through a pointer that has the name of the slot. Only the managed frame has it.
    /// </summary>
    HeapStorage
}
