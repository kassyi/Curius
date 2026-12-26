using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Core;

/// <summary>
/// An array that a variable kept across a split may lie in (<see cref="ManagedHeldReference{T}"/>). For generated code
/// only.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct ManagedReferenceOwner
{
    private readonly nint _byteLength;

    internal ManagedReferenceOwner(Array? array, nint byteLength)
    {
        Array = array;
        _byteLength = byteLength;
    }

    internal Array? Array { get; }

    // Whether variable lies in the array, and how many bytes after its first element.
    // [WHY] Both references are live where they are subtracted, so a collection that moves the array moves both
    internal bool TryGetOffset<T>(ref readonly T variable, out nint offset)
    {
        if (Array is null)
        {
            offset = 0;
            return false;
        }

        offset = Unsafe.ByteOffset(ref MemoryMarshal.GetArrayDataReference(Array),
            ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in variable)));
        return offset >= 0 && offset < _byteLength;
    }
}
