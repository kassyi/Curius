using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// Describes to <see cref="HostAliasGroups.Find(ReadOnlySpan{nint}, ReadOnlySpan{byte}, string, HostAliasLayoutSource)"/>
/// the converted element type that carries the number <paramref name="key"/>.
/// </summary>
/// <param name="key">The launcher's number of the element type.</param>
/// <param name="layout">
/// The layout to fill: <see cref="HostAliasLayout.Of{T, TShadow}"/> and the generated <c>AliasLayout_</c> of the type.
/// A number that the launcher does not know leaves it empty.
/// </param>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate void HostAliasLayoutSource(int key, HostAliasLayout layout);

/// <summary>
/// Where each field of a converted element type lies on the host and on the device, so that arguments of different
/// element types that overlap one memory can share one device region (<see cref="HostAliasPlacement"/>).
/// </summary>
/// <remarks>
/// The generated <c>AliasLayout_</c> methods fill it only for a launch whose arguments overlap. The host offsets are read
/// from a value of the type, because the CLR places the fields of a struct that holds references itself.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class HostAliasLayout
{
    private readonly List<Field> _fields = [];
    private Field[]? _byHost;
    private Field[]? _byDevice;

    /// <summary>One field: bytes that the device reads as they are, or one reference or view.</summary>
    /// <param name="Host">The offset in the host element.</param>
    /// <param name="Device">The offset in the device element, or -1 for a field that the device does not have.</param>
    /// <param name="HostSize">The size on the host.</param>
    /// <param name="DeviceSize">The size on the device.</param>
    /// <param name="Reference">
    /// The type of an array or view field, or of a reference that the device does not have; <see langword="null"/> for
    /// bytes.
    /// </param>
    internal readonly record struct Field(nint Host, nint Device, nint HostSize, nint DeviceSize, Type? Reference);

    // Makes a pinned array of the element type, and copies elements into bytes of such an array with write barriers
    internal delegate Array StorageFactory(int length);

    internal delegate void ElementCopier(nint source, ref byte destination, int count);

    /// <summary>The size of the element on the host, 0 while no type was given (<see cref="Of{T, TShadow}"/>).</summary>
    internal nint HostSize { get; private set; }

    /// <summary>The size of the element on the device.</summary>
    internal nint DeviceSize { get; private set; }

    /// <summary>Whether the elements hold references.</summary>
    internal bool HoldsReferences { get; private set; }

    internal StorageFactory? CreateStorage { get; private set; }

    internal ElementCopier? CopyElements { get; private set; }

    /// <summary>The fields by their host offset.</summary>
    internal ReadOnlySpan<Field> ByHost => _byHost ??= Join();

    /// <summary>The fields that the device has, by their device offset.</summary>
    internal ReadOnlySpan<Field> ByDevice => _byDevice ??= SortByDevice();

    /// <summary>Names the element type and its device layout.</summary>
    /// <typeparam name="T">The host element type.</typeparam>
    /// <typeparam name="TShadow">The device layout of the element (the native shadow struct).</typeparam>
    public void Of<T, TShadow>()
    {
        HostSize = Unsafe.SizeOf<T>();
        DeviceSize = Unsafe.SizeOf<TShadow>();
        HoldsReferences = RuntimeHelpers.IsReferenceOrContainsReferences<T>();
        // [WHY] Pinned: a view of another element type (HostAliasMemoryManager<T>) has no handle that pins references
        CreateStorage = static length => GC.AllocateArray<T>(length, pinned: true);
        CopyElements = CopyElementsOf<T>;
    }

    /// <summary>Adds bytes that the device reads as they are.</summary>
    /// <param name="host">The offset in the host element.</param>
    /// <param name="device">The offset in the device element.</param>
    /// <param name="size">The number of bytes.</param>
    public void Add(nint host, nint device, nint size) => _fields.Add(new Field(host, device, size, size, null));

    /// <summary>Adds an array or view field, which the device holds as a <see cref="CuriusArrayProxy"/>.</summary>
    /// <param name="host">The offset in the host element.</param>
    /// <param name="device">The offset in the device element.</param>
    /// <typeparam name="TField">The type of the field.</typeparam>
    public void AddArray<TField>(nint host, nint device) =>
        _fields.Add(new Field(host, device, Unsafe.SizeOf<TField>(), Unsafe.SizeOf<CuriusArrayProxy>(),
            typeof(TField)));

    /// <summary>Adds a field that the device does not have.</summary>
    /// <param name="host">The offset in the host element.</param>
    /// <typeparam name="TField">The type of the field.</typeparam>
    public void AddHostOnly<TField>(nint host) =>
        _fields.Add(new Field(host, -1, Unsafe.SizeOf<TField>(), 0, typeof(TField)));

    /// <summary>The offset of <paramref name="field"/> from the start of <paramref name="value"/>.</summary>
    /// <param name="value">A value of the struct.</param>
    /// <param name="field">A field of <paramref name="value"/>.</param>
    /// <typeparam name="T">The struct.</typeparam>
    /// <typeparam name="TField">The type of the field.</typeparam>
    public static nint OffsetOf<T, TField>(ref readonly T value, ref readonly TField field) =>
        Unsafe.ByteOffset(
            ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in value)),
            ref Unsafe.As<TField, byte>(ref Unsafe.AsRef(in field)));

    /// <summary>The offset of the value in a <c>Nullable&lt;T&gt;</c>.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    public static nint ValueOffsetOf<T>()
        where T : struct
    {
        T? nullable = default(T);
        return OffsetOf(in nullable, in Nullable.GetValueRefOrDefaultRef(in nullable));
    }

    /// <summary>Adds the <c>HasValue</c> of a <c>Nullable&lt;T&gt;</c>, one byte at the start on the device.</summary>
    /// <param name="host">The offset of the nullable in the host element.</param>
    /// <param name="device">The offset of the nullable in the device element.</param>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <remarks>
    /// The CLR places a value that holds references before <c>HasValue</c> and any other value after it. The byte that
    /// follows from the value's offset is checked with a null and a default value.
    /// </remarks>
    public void AddHasValue<T>(nint host, nint device)
        where T : struct
    {
        T? none = null;
        T? some = default(T);
        var at = ValueOffsetOf<T>() > 0 ? 0 : Unsafe.SizeOf<T>();
        if (Unsafe.AddByteOffset(ref Unsafe.As<T?, byte>(ref none), at) != 0 ||
            Unsafe.AddByteOffset(ref Unsafe.As<T?, byte>(ref some), at) != 1)
        {
            throw new InvalidOperationException($"The HasValue of Nullable<{typeof(T)}> is not at byte {at}.");
        }

        Add(host + at, device, 1);
    }

    // The fields by their host offset, bytes that follow each other on both sides joined
    // [WHY] Two fields of an explicit struct may lie on the same bytes (a union), and the walks of HostAliasPlacement
    // expect each byte in one field
    private Field[] Join()
    {
        var sorted = _fields.ToArray();
        Array.Sort(sorted, static (a, b) => a.Host.CompareTo(b.Host));
        var joined = new List<Field>(sorted.Length);
        foreach (var field in sorted)
        {
            if (joined.Count > 0 && joined[^1] is { Reference: null } last && field.Reference is null &&
                field.Host <= last.Host + last.HostSize && field.Device - field.Host == last.Device - last.Host)
            {
                var size = nint.Max(last.HostSize, field.Host + field.HostSize - last.Host);
                joined[^1] = last with { HostSize = size, DeviceSize = size };
            }
            else
            {
                joined.Add(field);
            }
        }

        return joined.ToArray();
    }

    private Field[] SortByDevice()
    {
        var sorted = Array.FindAll(ByHost.ToArray(), static f => f.Device >= 0);
        Array.Sort(sorted, static (a, b) => a.Device.CompareTo(b.Device));
        return sorted;
    }

    private static unsafe void CopyElementsOf<T>(nint source, ref byte destination, int count) =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef<T>((void*)source), count)
            .CopyTo(MemoryMarshal.CreateSpan(ref Unsafe.As<byte, T>(ref destination), count));
}
