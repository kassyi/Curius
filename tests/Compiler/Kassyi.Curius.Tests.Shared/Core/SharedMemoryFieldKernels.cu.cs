// ReSharper disable All
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>A ref struct whose field is the memory of a <c>SharedMemory&lt;T&gt;</c> declaration (#2163).</summary>
public ref struct SharedHolder
{
    public SharedMemory<int> Tile;
}

/// <summary>A ref struct that exposes a <c>SharedMemory&lt;T&gt;</c> through a computed property (#2163).</summary>
public ref struct SharedPropertyHolder
{
    private SharedMemory<int> _tile;

    public SharedMemory<int> Tile
    {
        get => _tile;
        set => _tile = value;
    }
}

/// <summary>
/// A ref struct whose <c>[GpuReadOnly]</c> <c>SharedMemory&lt;T&gt;</c> field is a readonly handle: the handle is
/// const, its elements are not (#2406).
/// </summary>
public ref struct ReadOnlySharedHolder
{
    [GpuReadOnly]
    public SharedMemory<int> Tile;
}

/// <summary>
/// A ref struct whose field is the memory of a user struct, which is defined after it here and only named in the type
/// argument: the device text has to define the item first (#2163).
/// </summary>
public ref struct SharedItemHolder
{
    public SharedMemory<SharedZItem> Items;
}

/// <summary>The element of <see cref="SharedItemHolder.Items"/>.</summary>
public struct SharedZItem
{
    public int V;
    public int W;
}

/// <summary>
/// A <c>SharedMemory&lt;T&gt;</c> field of a ref struct is a pointer on the device, as a local is. Each thread writes
/// and reads its own element and the holder is not live across a barrier, so no barrier splits the kernels.
/// </summary>
public static partial class SharedMemoryFieldKernels
{
    [GpuDeviceFunction]
    public static void WriteThroughRef(ref SharedHolder holder, int index, int value)
    {
        holder.Tile[index] = value;
    }

    [GpuDeviceFunction]
    public static void WriteThroughIn(in SharedHolder holder, int index, int value)
    {
        holder.Tile[index] = value;
    }

    [GpuKernel]
    public static void FieldWriteReadKernel(int[] data)
    {
        int t = ThreadIndex.X;
        SharedHolder h = default;
        h.Tile = new SharedMemory<int>(64);
        h.Tile[t] = t + 1;
        data[t] = h.Tile[t];
    }

    [GpuKernel]
    public static void FieldFromLocalKernel(int[] data)
    {
        int t = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        SharedHolder h = default;
        h.Tile = s;
        h.Tile[t] = 5 + t;
        data[t] = s[t];
    }

    [GpuKernel]
    public static void FieldPassedByRefKernel(int[] data)
    {
        int t = ThreadIndex.X;
        SharedHolder h = default;
        h.Tile = new SharedMemory<int>(8);
        WriteThroughRef(ref h, t, 10 + t);
        data[t] = h.Tile[t];
    }

    [GpuKernel]
    public static void FieldPassedByInKernel(int[] data)
    {
        int t = ThreadIndex.X;
        SharedHolder h = default;
        h.Tile = new SharedMemory<int>(8);
        WriteThroughIn(in h, t, 20 + t);
        data[t] = h.Tile[t];
    }

    [GpuKernel]
    public static void PropertyWriteReadKernel(int[] data)
    {
        int t = ThreadIndex.X;
        var c = new SharedMemory<int>(8);
        SharedPropertyHolder h = default;
        h.Tile = c;
        h.Tile[t] = 50 + t;
        data[t] = c[t];
    }

    [GpuKernel]
    public static void UserStructFieldKernel(int[] data)
    {
        int t = ThreadIndex.X;
        SharedItemHolder h = default;
        h.Items = new SharedMemory<SharedZItem>(8);
        h.Items[t].V = 60 + t;
        h.Items[t].W = 2;
        data[t] = h.Items[t].V * h.Items[t].W;
    }

    // An element write through a [GpuReadOnly] field compiles (T* const, not const T*). No write to such a field
    // compiles, so a holder has no memory: the write is behind a branch that the launch does not take
    [GpuKernel]
    public static void ReadOnlyFieldElementWriteKernel(int[] data, int write)
    {
        int t = ThreadIndex.X;
        ReadOnlySharedHolder h = default;
        if (write != 0)
        {
            h.Tile[t] = write;
        }

        data[t] = 30 + t;
    }

    // Two declarators: each one carries the star of its SharedMemory<T>
    [GpuKernel]
    public static void ForRefLocalsKernel(int[] data)
    {
        int t = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var b = new SharedMemory<int>(8);
        int i = 0;
        for (ref SharedMemory<int> x = ref a, y = ref b; i < 1; i++)
        {
            x[t] = t;
            y[t] = 10 * t;
        }

        for (ref readonly SharedMemory<int> x = ref a, y = ref b; i < 2; i++)
        {
            data[t] = x[t] + y[t];
        }
    }

    [GpuKernel]
    public static void LocalFunctionRefReturnKernel(int[] data)
    {
        int t = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var b = new SharedMemory<int>(8);
        Pick(ref b) = a;
        b[t] = 90 + t;
        data[t] = a[t];

        static ref SharedMemory<int> Pick(ref SharedMemory<int> x) => ref x;
    }
}
