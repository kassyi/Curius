namespace Kassyi.Curius.Compiler.Ir.Splitting;

/// <summary>
/// Where the temporaries of a split plan live across the split: it decides which values and locations the plan can keep.
/// </summary>
internal enum IrSpillForm
{
    /// <summary>
    /// The frame of the CPU state machine: a field per temporary, which holds a value only. Of the ref structs it
    /// stores those that hold only values (<see cref="FrameHeldRefStructs"/>), and of the references the address of a
    /// variable in the memory of the launch (<see cref="LaunchMemoryReferences"/>).
    /// </summary>
    Frame,

    /// <summary>
    /// The stack of one GPU thread (the CPU stack models): a temporary is a local of the method, which holds a
    /// reference and a ref struct across the split as well.
    /// </summary>
    Stack
}
