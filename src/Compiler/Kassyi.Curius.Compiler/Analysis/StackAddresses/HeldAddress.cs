namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The addresses of the current call that a value may hold (<see cref="StackAddressFlow"/>), by where they point and
/// by the type that holds them.
/// </summary>
/// <remarks>
/// [WHY] A pointer and an integer are kept apart so that a function that takes a scratch buffer on the stack and
/// returns a <c>long</c> (a sum, a wide integer) is not taken for one that returns the address of the buffer: a value
/// passes from one to the other only where a conversion does it.
/// </remarks>
[Flags]
internal enum HeldAddress
{
    /// <summary>No address of the current call.</summary>
    None = 0,

    /// <summary>
    /// The address of a local or a by-value parameter (<c>&amp;v</c>). The state machine moves a local that a barrier
    /// follows in its scope into the frame of the thread, where the address stays valid.
    /// </summary>
    Variable = 1,

    /// <summary>A pointer into a <c>stackalloc</c> block, which ends when the state machine returns.</summary>
    BlockPointer = 2,

    /// <summary>The address of a <c>stackalloc</c> block as an integer.</summary>
    BlockInteger = 4,

    /// <summary>The address of a <c>stackalloc</c> block in either form.</summary>
    Block = BlockPointer | BlockInteger
}
