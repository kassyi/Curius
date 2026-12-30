// ReSharper disable All
using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// A <c>SharedMemory&lt;T&gt;</c> passed by <c>in</c>, <c>ref readonly</c> or <c>ref</c>, and a local that is passed by
/// <c>ref</c>, assigned again or aliased by a <c>ref</c> local (#2406, #2123). <c>SharedMemory&lt;T&gt;</c> is a
/// <c>readonly ref struct</c>, so an <c>in</c> parameter can still write the elements of the memory it holds. Each
/// thread writes and reads its own element, so no barrier is needed.
/// </summary>
public static partial class SharedMemoryRefFormsKernels
{
    [GpuDeviceFunction]
    public static void StoreThroughIn(in SharedMemory<int> memory, int index, int value)
    {
        memory[index] = value;
    }

    [GpuDeviceFunction]
    public static void StoreThroughRefReadOnly(ref readonly SharedMemory<int> memory, int index, int value)
    {
        memory[index] = value;
    }

    [GpuDeviceFunction]
    public static ref readonly SharedMemory<int> PickReadOnly(in SharedMemory<int> memory) => ref memory;

    [GpuDeviceFunction]
    public static int StoreAndLoadThroughIn(in SharedMemory<int> memory, int index, int value)
    {
        memory[index] = value;
        return memory[index];
    }

    // The in parameter and the ref parameter are the same variable: after the assignment, in sees the new memory
    [GpuDeviceFunction]
    public static void AssignThenStoreThroughIn(in SharedMemory<int> read, ref SharedMemory<int> write,
        SharedMemory<int> other, int index)
    {
        write = other;
        read[index] = 7;
    }

    [GpuDeviceFunction]
    public static void PickRef(SharedMemory<int> a, ref SharedMemory<int> result)
    {
        result = a;
    }

    [GpuKernel]
    public static void InElementWriteKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        StoreThroughIn(in s, tid, tid + 1);
        output[tid] = s[tid];
    }

    // A count that is not a C# constant: the memory is placed in the launch's dynamic shared memory on CUDA
    [GpuKernel]
    public static void InElementWriteDynamicKernel(int[] output, int count)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(count);
        StoreThroughIn(in s, tid, tid + 1);
        output[tid] = s[tid];
    }

    // A creation passed as an in argument is a temporary that the call takes the address of
    [GpuKernel]
    public static void InCreationArgumentKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        output[tid] = StoreAndLoadThroughIn(new SharedMemory<int>(8), tid, tid + 51);
    }

    // The local lives across the barrier, so the CPU state machine keeps it in its frame
    [GpuKernel]
    public static void InFrameLocalKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        Gpu.SyncThreads();
        StoreThroughIn(in s, tid, tid + 41);
        output[tid] = s[tid];
    }

    // The element of the memory that a ref readonly return gives back is written
    [GpuKernel]
    public static void RefReadOnlyReturnElementWriteKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        PickReadOnly(in s)[tid] = tid + 61;
        output[tid] = s[tid];
    }

    [GpuKernel]
    public static void InWithoutKeywordKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        StoreThroughIn(s, tid, tid + 11);
        output[tid] = s[tid];
    }

    [GpuKernel]
    public static void RefReadOnlyElementWriteKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        StoreThroughRefReadOnly(in s, tid, tid + 21);
        output[tid] = s[tid];
    }

    [GpuKernel]
    public static void InAndRefOfOneLocalKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var s = new SharedMemory<int>(8);
        var other = new SharedMemory<int>(8);
        AssignThenStoreThroughIn(in s, ref s, other, tid);
        output[tid] = other[tid];
    }

    [GpuKernel]
    public static void StaticLocalRefKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var o = new SharedMemory<int>(8);
        PickRef(a, ref o);
        o[tid] = tid + 1;
        output[tid] = a[tid];
    }

    [GpuKernel]
    public static void DynamicLocalRefKernel(int[] output, int count)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(count);
        var o = new SharedMemory<int>(count);
        PickRef(a, ref o);
        o[tid] = tid + 1;
        output[tid] = a[tid];
    }

    // pick != 0: o is a; otherwise o stays its own memory and a keeps what it held
    [GpuKernel]
    public static void StaticLocalReassignedKernel(int[] output, int pick)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var o = new SharedMemory<int>(8);
        a[tid] = 100 + tid;
        if (pick != 0)
        {
            o = a;
        }

        o[tid] = tid + 1;
        output[tid] = a[tid];
    }

    [GpuKernel]
    public static void StaticLocalRefLocalKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var o = new SharedMemory<int>(8);
        ref var r = ref o;
        r = a;
        o[tid] = tid + 1;
        output[tid] = a[tid];
    }

    // A ref local bound to a SharedMemory<T> field: assigning through it assigns the field, so the field then holds a
    [GpuKernel]
    public static void FieldRefLocalKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        ref var alias = ref holder.Memory;
        alias = a;
        alias[tid] = 100;
        holder.Memory[tid] = tid + 1;
        output[tid] = a[tid];
    }

    // A SharedMemory<T> field passed by ref: the callee assigns the field
    [GpuKernel]
    public static void FieldRefArgumentKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        PickRef(a, ref holder.Memory);
        holder.Memory[tid] = tid + 1;
        output[tid] = a[tid];
    }

    // The field in parentheses is still the field: the callee assigns it
    [GpuKernel]
    public static void FieldRefParenthesizedArgumentKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        PickRef(a, ref (holder.Memory));
        holder.Memory[tid] = tid + 1;
        output[tid] = a[tid];
    }

    // A ref local bound to the field in parentheses aliases the field
    [GpuKernel]
    public static void FieldRefParenthesizedLocalKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        ref var alias = ref (holder.Memory);
        alias = a;
        holder.Memory[tid] = tid + 1;
        output[tid] = a[tid];
    }

    [GpuDeviceFunction]
    public static int Flip(ref int which)
    {
        which = 1 - which;
        return 0;
    }

    [GpuDeviceFunction]
    public static void PickRefAt(ref SharedMemory<int> result, SharedMemory<int> a, int unused)
    {
        result = a;
    }

    // A later argument writes which, that the field argument reads, so the field argument is evaluated into a
    // temporary first (#608): the temporary is the location of the first holder's field, which the callee assigns
    [GpuKernel]
    public static void FieldRefSequencedArgumentKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var first = new SharedMemoryRefHolder();
        first.Memory = new SharedMemory<int>(8);
        var second = new SharedMemoryRefHolder();
        second.Memory = new SharedMemory<int>(8);
        int which = 0;
        PickRefAt(ref (which == 0 ? ref first : ref second).Memory, a, Flip(ref which));
        first.Memory[tid] = tid + 1;
        output[tid] = a[tid];
    }

    [GpuDeviceFunction]
    public static ref SharedMemory<int> MemoryOf(ref SharedMemoryRefHolder holder) => ref holder.Memory;

    // A ref return of the field: assigning through it assigns the field
    [GpuKernel]
    public static void FieldRefReturnKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        MemoryOf(ref holder) = a;
        holder.Memory[tid] = tid + 1;
        output[tid] = a[tid];
    }

    [GpuDeviceFunction]
    public static void StoreThroughInHolder(in SharedMemoryRefHolder holder, int index, int value)
    {
        holder.Memory[index] = value;
    }

    [GpuDeviceFunction]
    public static void StoreThroughHandle(SharedMemory<int> memory, int index, int value)
    {
        memory[index] = value;
    }

    [GpuDeviceFunction]
    public static void StoreThroughInHolderCopy(in SharedMemoryRefHolder holder, int index, int value)
    {
        StoreThroughHandle(holder.Memory, index, value);
    }

    [GpuDeviceFunction]
    public static ref readonly SharedMemory<int> MemoryOfReadOnly(in SharedMemoryRefHolder holder) => ref holder.Memory;

    // The field read through an in holder is a readonly handle, whose elements stay writable
    [GpuKernel]
    public static void InHolderFieldElementWriteKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        StoreThroughInHolder(in holder, tid, tid + 1);
        output[tid] = holder.Memory[tid];
    }

    // The field read through an in holder is copied by value into a SharedMemory<T> parameter
    [GpuKernel]
    public static void InHolderFieldCopyKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        StoreThroughInHolderCopy(in holder, tid, tid + 1);
        output[tid] = holder.Memory[tid];
    }

    // A ref readonly return of the field: its elements are written through it
    [GpuKernel]
    public static void FieldRefReadOnlyReturnElementWriteKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        MemoryOfReadOnly(in holder)[tid] = tid + 1;
        output[tid] = holder.Memory[tid];
    }

    // A ref property that returns the field: the callee assigns the field through it
    [GpuKernel]
    public static void FieldRefPropertyKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        PickRef(a, ref holder.MemoryRef);
        holder.Memory[tid] = tid + 1;
        output[tid] = a[tid];
    }

    [GpuKernel]
    public static void FieldRefLocalFunctionKernel(int[] output)
    {
        int tid = ThreadIndex.X;
        var a = new SharedMemory<int>(8);
        var holder = new SharedMemoryRefHolder();
        holder.Memory = new SharedMemory<int>(8);
        MemoryOfLocal(ref holder) = a;
        ReadOnlyMemoryOfLocal(in holder)[tid] = tid + 1;
        output[tid] = a[tid];

        static ref SharedMemory<int> MemoryOfLocal(ref SharedMemoryRefHolder h) => ref h.Memory;

        static ref readonly SharedMemory<int> ReadOnlyMemoryOfLocal(in SharedMemoryRefHolder h) => ref h.Memory;
    }
}

/// <summary>A ref struct that holds a <c>SharedMemory&lt;T&gt;</c> in a field, for the ref forms of a field.</summary>
public ref struct SharedMemoryRefHolder
{
    public SharedMemory<int> Memory;
#pragma warning disable CS0436 // The compiler assemblies also define UnscopedRefAttribute; the source definition wins
    [UnscopedRef]
    public ref SharedMemory<int> MemoryRef => ref Memory;
#pragma warning restore CS0436
}
