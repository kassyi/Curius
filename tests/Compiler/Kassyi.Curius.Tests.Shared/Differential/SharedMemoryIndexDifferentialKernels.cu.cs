#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A handle in a struct, which carries no constant count.</summary>
public ref struct SharedMemoryIndexHolder
{
    public SharedMemory<int> Cells;
}

/// <summary>
/// Kernels that take an element of a <see cref="SharedMemory{T}"/> of <see cref="Count"/> elements with an index from
/// the launch, through each kind of handle: a local, a parameter, a <c>ref</c>, a field, a result, one with a count of
/// the launch. <c>o[0]</c> is the element and <c>o[1]</c> records a call next to the check. Each kernel runs on one thread.
/// </summary>
public static partial class SharedMemoryIndexDifferentialKernels
{
    /// <summary>The number of elements of each shared memory.</summary>
    public const int Count = 4;

    [GpuKernel]
    public static void ReadKernel(int[] o, int[] index, int count)
    {
        var cells = new SharedMemory<int>(Count);
        Fill(cells);
        o[0] = cells[index[0]];
    }

    [GpuKernel]
    public static void DynamicReadKernel(int[] o, int[] index, int count)
    {
        var cells = new SharedMemory<int>(count);
        Fill(cells);
        o[0] = cells[index[0]];
    }

    [GpuKernel]
    public static void ParameterReadKernel(int[] o, int[] index, int count)
    {
        var cells = new SharedMemory<int>(Count);
        Fill(cells);
        o[0] = Read(cells, index[0]);
    }

    [GpuKernel]
    public static void RefParameterReadKernel(int[] o, int[] index, int count)
    {
        var cells = new SharedMemory<int>(Count);
        Fill(cells);
        o[0] = ReadThroughRef(ref cells, index[0]);
    }

    [GpuKernel]
    public static void FieldReadKernel(int[] o, int[] index, int count)
    {
        SharedMemoryIndexHolder holder = default;
        holder.Cells = new SharedMemory<int>(Count);
        Fill(holder.Cells);
        o[0] = holder.Cells[index[0]];
    }

    [GpuKernel]
    public static void ReturnedReadKernel(int[] o, int[] index, int count)
    {
        var cells = new SharedMemory<int>(Count);
        Fill(cells);
        o[0] = Same(cells)[index[0]];
    }

    [GpuKernel]
    public static void RefElementKernel(int[] o, int[] index, int count)
    {
        var cells = new SharedMemory<int>(Count);
        Fill(cells);
        ref int cell = ref cells[index[0]];
        cell += 0;
        o[0] = cell;
    }

    [GpuKernel]
    public static void CompoundKernel(int[] o, int[] index, int count)
    {
        var cells = new SharedMemory<int>(Count);
        Fill(cells);
        cells[index[0]] += 0;
        o[0] = cells[index[0]];
    }

    // C# takes the element before it evaluates the value: the call is not made when the index is out of range
    [GpuKernel]
    public static void StoreThenCallKernel(int[] o, int[] index, int count)
    {
        var cells = new SharedMemory<int>(Count);
        Fill(cells);
        cells[index[0]] = Note(o);
        o[0] = cells[index[0]] * 10;
    }

    // The handle keeps the count it was created with, not the size of the memory behind it
    [GpuKernel]
    public static void SmallerAgainKernel(int[] o, int[] index, int count)
    {
        int value = 0;
        for (int size = count * 2; size >= count; size -= count)
        {
            var cells = new SharedMemory<int>(size);
            Fill(cells);
            if (size == count)
            {
                value = cells[index[0]];
            }
        }

        o[0] = value;
    }

    [GpuDeviceFunction]
    private static void Fill(SharedMemory<int> cells)
    {
        for (int i = 0; i < Count; i++)
        {
            cells[i] = (i + 1) * 10;
        }
    }

    [GpuDeviceFunction]
    private static int Read(SharedMemory<int> cells, int index) => cells[index];

    [GpuDeviceFunction]
    private static int ReadThroughRef(ref SharedMemory<int> cells, int index) => cells[index];

    [GpuDeviceFunction]
    private static SharedMemory<int> Same(SharedMemory<int> cells) => cells;

    [GpuDeviceFunction]
    private static int Note(int[] o)
    {
        o[1] = 7;
        return 3;
    }
}
