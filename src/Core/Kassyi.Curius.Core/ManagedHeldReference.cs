using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Core;

/// <summary>
/// The address of a variable that a state machine of the managed path keeps in its frame across a split: an element that
/// C# selects before the split and reads or writes after it. For generated code only.
/// </summary>
/// <typeparam name="T">The type of the variable.</typeparam>
/// <remarks>
/// [WHY] A class cannot have a <c>ref</c> field. The address stays valid because the launch pins the data of its
/// arguments, and allocates the shared memory pinned, until the grid ends;
/// <see cref="ManagedGpuContext.__curius_hold_reference{T}"/> refuses any other variable.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct ManagedHeldReference<T>
{
    private readonly nint _address;

    internal ManagedHeldReference(nint address) => _address = address;

    /// <summary>Gets the variable.</summary>
    public unsafe ref T Value => ref Unsafe.AsRef<T>((void*)_address);
}
