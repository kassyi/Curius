using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Core;

/// <summary>
/// The variable that a state machine of the managed path keeps in its frame across a split: an element that C# selects
/// before the split and reads or writes after it. For generated code only.
/// </summary>
/// <typeparam name="T">The type of the variable.</typeparam>
/// <remarks>
/// [WHY] A class cannot have a <c>ref</c> field. An address stays valid because the launch pins the data of its
/// arguments, and allocates the shared memory pinned, until the grid ends. An element of an array that the garbage
/// collector may move is the array and the offset of the element.
/// <see cref="ManagedGpuContext.__curius_hold_reference{T}"/> refuses any other variable.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct ManagedHeldReference<T>
{
    // The array that holds the variable, or null when _position is the address of the variable
    private readonly Array? _owner;
    private readonly nint _position;

    internal ManagedHeldReference(nint address) => _position = address;

    internal ManagedHeldReference(Array? owner, nint offset)
    {
        _owner = owner;
        _position = offset;
    }

    /// <summary>Gets the variable.</summary>
    public unsafe ref T Value => ref _owner is null
        ? ref Unsafe.AsRef<T>((void*)_position)
        : ref Unsafe.As<byte, T>(ref Unsafe.AddByteOffset(ref MemoryMarshal.GetArrayDataReference(_owner), _position));
}
