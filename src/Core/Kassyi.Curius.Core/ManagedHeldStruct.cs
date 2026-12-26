using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Core;

/// <summary>
/// The value of a ref struct that a state machine of the managed path keeps in its frame across a split. For generated
/// code only.
/// </summary>
/// <typeparam name="T">A ref struct whose fields hold only values: no reference, no array and no span.</typeparam>
/// <remarks>
/// [WHY] A class cannot have a field of a ref struct, so the frame keeps the bytes of the value. The garbage collector does
/// not see a reference in them, so a type that holds one is refused.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct ManagedHeldStruct<T>
    where T : allows ref struct
{
    private byte[]? _bytes;

    /// <summary>Gets the kept value, or the default value before the first <see cref="Store"/>.</summary>
    public ref T Value => ref Unsafe.As<byte, T>(ref MemoryMarshal.GetArrayDataReference(_bytes ??= Allocate()));

    /// <summary>Keeps a copy of <paramref name="value"/>.</summary>
    /// <param name="value">The value.</param>
    public void Store(scoped T value) =>
        Unsafe.WriteUnaligned(ref MemoryMarshal.GetArrayDataReference(_bytes ??= Allocate()), value);

    private static byte[] Allocate() =>
        RuntimeHelpers.IsReferenceOrContainsReferences<T>()
            ? throw new NotSupportedException(
                "The managed CPU state machine cannot keep a ref struct that holds a reference across a split.")
            : new byte[Unsafe.SizeOf<T>()];
}
