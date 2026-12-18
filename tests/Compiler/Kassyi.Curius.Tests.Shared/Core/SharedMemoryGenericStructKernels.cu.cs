// ReSharper disable All
using System;
using System.Collections;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// A generic struct whose members declare a <c>SharedMemory&lt;int&gt;</c> each (#543). A declaration in a member of
/// a generic struct is one buffer per closed struct type, as the buffer of a member function of a class template on
/// CUDA. The struct writes or reads its buffer by the mode its fields hold.
/// </summary>
public partial struct SharedGenericCell<T> where T : unmanaged
{
    public bool Write;
    public int Lane;
    public int Input;
    public int Output;

    // An auto-property runs no code, so it reaches no buffer and needs no scope
    public int Tag { get; set; }

    public int Cell
    {
        get
        {
            var memory = new SharedMemory<int>(32);
            if (Write)
            {
                memory[Lane] = Input;
                return 0;
            }

            return memory[Lane];
        }
    }

    public int Stored
    {
        set
        {
            var memory = new SharedMemory<int>(32);
            if (Write)
            {
                memory[Lane] = value;
            }
            else
            {
                Output = memory[Lane];
            }
        }
    }

    // A static method is emitted once for the struct definition, so its buffer is one for every closed type
    [GpuDeviceFunction]
    public static int StaticCell(bool write, int lane, int input)
    {
        var memory = new SharedMemory<int>(32);
        if (write)
        {
            memory[lane] = input;
            return 0;
        }

        return memory[lane];
    }

}

/// <summary>
/// A struct that is not generic but sits in a generic one: <c>Outer&lt;byte&gt;.Inner</c> and
/// <c>Outer&lt;short&gt;.Inner</c> are two types, so two buffers (#543).
/// </summary>
public struct SharedGenericOuter<T> where T : unmanaged
{
    public struct Inner
    {
        public bool Write;
        public int Lane;
        public int Input;

        public int Cell
        {
            get
            {
                var memory = new SharedMemory<int>(32);
                if (Write)
                {
                    memory[Lane] = Input;
                    return 0;
                }

                return memory[Lane];
            }
        }
    }
}

/// <summary>
/// A generic ref struct with the same getter: the closed ref struct is the type key of the use, as a struct is (#543).
/// </summary>
public ref struct SharedGenericRefCell<T> where T : unmanaged
{
    public bool Write;
    public int Lane;
    public int Input;

    public int Cell
    {
        get
        {
            var memory = new SharedMemory<int>(32);
            if (Write)
            {
                memory[Lane] = Input;
                return 0;
            }

            return memory[Lane];
        }
    }
}

/// <summary>
/// A generic struct whose members reach the one buffer of <c>Slot</c>, each in a form that the managed copy has to wrap
/// in its own way (#543). <c>Plain</c> runs code that reaches no declaration.
/// </summary>
public unsafe struct SharedGenericForms<T> where T : unmanaged
{
    public int Lane;

    public SharedGenericForms(int lane, int value)
    {
        Lane = lane;
        Stored = value;
    }

    public SharedMemory<int> Buffer => new SharedMemory<int>(32);

    public ref int Slot => ref Buffer[Lane];

    public ref readonly int ReadOnlySlot => ref Buffer[Lane];

    public int* Pointer
    {
        get
        {
            fixed (int* start = &Buffer[0])
            {
                return start + Lane;
            }
        }
    }

    public int Stored
    {
        get => Buffer[Lane];
        set => Buffer[Lane] = value;
    }

    public int Plain => Lane * 2;
}

/// <summary>Holds a <see cref="SharedGenericForms{T}"/> in a field, for a nested initializer.</summary>
public struct SharedGenericFormsHolder<T> where T : unmanaged
{
    public SharedGenericForms<T> Inner;
}

/// <summary>Creates a <see cref="SharedGenericForms{T}"/> in device functions without a barrier.</summary>
public static partial class SharedGenericFormsCreation
{
    [GpuDeviceFunction]
    public static void CreateOfByte(int lane, int value)
    {
        var created = new SharedGenericForms<byte>(lane, value);
    }

    [GpuDeviceFunction]
    public static void CreateOfShort(int lane, int value)
    {
        var created = new SharedGenericForms<short>(lane, value);
    }
}

/// <summary>
/// A generic struct whose members that reach the buffer of <c>Slot</c> are partial: their defining declarations hold no
/// code (#543).
/// </summary>
public unsafe partial struct SharedGenericPartialForms<T> where T : unmanaged
{
    public int Lane;

    public partial int Stored { get; set; }

    public int* Source
    {
        get
        {
            fixed (int* start = &Buffer[0])
            {
                return start + Lane;
            }
        }
        set => Buffer[Lane] = *value;
    }
}

public unsafe partial struct SharedGenericPartialForms<T> where T : unmanaged
{
    private SharedMemory<int> Buffer => new SharedMemory<int>(32);

    public partial int Stored
    {
        get => Buffer[Lane];
        set => Buffer[Lane] = value;
    }
}

/// <summary>
/// A non-generic struct with the same members, to show that the key of a non-generic struct does not change (#543).
/// </summary>
public struct SharedPlainCell
{
    public bool Write;
    public int Lane;
    public int Input;

    public int Cell
    {
        get
        {
            var memory = new SharedMemory<int>(32);
            if (Write)
            {
                memory[Lane] = Input;
                return 0;
            }

            return memory[Lane];
        }
    }
}

/// <summary>
/// A generic struct with <c>Add</c> whose parameterless constructor writes the one buffer of <c>Stored</c>, so that a
/// collection expression runs a member that reaches a declaration.
/// </summary>
public struct SharedGenericBag<T> : IEnumerable where T : unmanaged
{
    public int Added;

    public SharedGenericBag()
    {
        Added = 0;
        Buffer[ThreadIndex.X] = 100 + ThreadIndex.X;
    }

    public SharedMemory<int> Buffer => new SharedMemory<int>(32);

    public int Stored
    {
        get => Buffer[ThreadIndex.X];
        set => Buffer[ThreadIndex.X] = value;
    }

    public void Add(int value) => Added += value;

    IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
}

/// <summary>
/// Kernels that write a generic struct member through one closed type, write it through another, and read it back
/// through the first (#543). Each thread uses its own element and a barrier separates the phases.
/// </summary>
public static partial class SharedMemoryGenericStructKernels
{
    // 100 + lane is what the first closed type wrote; 200 + lane is what the second one wrote
    [GpuKernel]
    public static void GetterKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericCell<byte>);
        first.Write = true;
        first.Lane = lane;
        first.Input = 100 + lane;
        int bad = first.Cell;
        Gpu.SyncThreads();

        var second = default(SharedGenericCell<short>);
        second.Write = true;
        second.Lane = lane;
        second.Input = 200 + lane;
        bad += second.Cell;
        Gpu.SyncThreads();

        var read = default(SharedGenericCell<byte>);
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }

    [GpuKernel]
    public static void SetterKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericCell<byte>);
        first.Write = true;
        first.Lane = lane;
        first.Stored = 100 + lane;
        Gpu.SyncThreads();

        var second = default(SharedGenericCell<short>);
        second.Write = true;
        second.Lane = lane;
        second.Stored = 200 + lane;
        Gpu.SyncThreads();

        var read = default(SharedGenericCell<byte>);
        read.Lane = lane;
        read.Stored = 0;
        output[lane] = read.Output;
    }

    // A deconstruction and a parenthesized target write through the setter in the scope of its closed struct: the
    // managed copy wraps the whole assignment, not its target, which must stay assignable
    [GpuKernel]
    public static void DeconstructionSetterKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericCell<byte>);
        first.Write = true;
        first.Lane = lane;
        int other;
        (first.Stored, (other, _)) = (100 + lane, (5, 0));
        Gpu.SyncThreads();

        var second = default(SharedGenericCell<short>);
        second.Write = true;
        second.Lane = lane;
        (second.Stored) = 200 + lane;
        Gpu.SyncThreads();

        var read = default(SharedGenericCell<byte>);
        read.Lane = lane;
        read.Stored = 0;
        output[lane] = read.Output + other - 5;
    }

    // A deconstruction that writes an auto-property of another closed type beside a setter still writes the setter in
    // the scope of its own closed struct: the auto-property reaches no buffer
    [GpuKernel]
    public static void DeconstructionWithAutoPropertyKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var second = default(SharedGenericCell<short>);
        second.Write = true;
        second.Lane = lane;
        second.Stored = 200 + lane;
        Gpu.SyncThreads();

        var first = default(SharedGenericCell<byte>);
        first.Write = true;
        first.Lane = lane;
        (first.Stored, second.Tag) = (100 + lane, 7);
        Gpu.SyncThreads();

        var read = default(SharedGenericCell<byte>);
        read.Lane = lane;
        read.Stored = 0;
        output[lane] = read.Output + second.Tag - 7;
    }

    // The later closed type's value is what the first one reads back: the static method has one buffer
    [GpuKernel]
    public static void StaticMethodKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        int bad = SharedGenericCell<byte>.StaticCell(true, lane, 100 + lane);
        Gpu.SyncThreads();

        bad += SharedGenericCell<short>.StaticCell(true, lane, 200 + lane);
        Gpu.SyncThreads();

        output[lane] = SharedGenericCell<byte>.StaticCell(false, lane, 0) + bad;
    }

    // No receiver is live across a barrier: each phase takes a new one
    [GpuKernel]
    public static void RefStructGetterKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        SharedGenericRefCell<byte> first = default;
        first.Write = true;
        first.Lane = lane;
        first.Input = 100 + lane;
        int bad = first.Cell;
        Gpu.SyncThreads();

        SharedGenericRefCell<short> second = default;
        second.Write = true;
        second.Lane = lane;
        second.Input = 200 + lane;
        bad += second.Cell;
        Gpu.SyncThreads();

        SharedGenericRefCell<byte> read = default;
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }

    // The write goes through a null-conditional getter and the read through a direct one: both are the buffer of
    // SharedGenericCell<byte>. A null receiver gives null, which ?? turns into 0
    [GpuKernel]
    public static void NullConditionalGetterKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var cell = default(SharedGenericCell<byte>);
        cell.Write = true;
        cell.Lane = lane;
        cell.Input = 100 + lane;
        SharedGenericCell<byte>? first = cell;
        int bad = first?.Cell ?? 1000;
        Gpu.SyncThreads();

        SharedGenericCell<byte>? none = null;
        bad += none?.Cell ?? 0;
        Gpu.SyncThreads();

        var read = default(SharedGenericCell<byte>);
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }

    [GpuKernel]
    public static void NestedTypeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericOuter<byte>.Inner);
        first.Write = true;
        first.Lane = lane;
        first.Input = 100 + lane;
        int bad = first.Cell;
        Gpu.SyncThreads();

        var second = default(SharedGenericOuter<short>.Inner);
        second.Write = true;
        second.Lane = lane;
        second.Input = 200 + lane;
        bad += second.Cell;
        Gpu.SyncThreads();

        var read = default(SharedGenericOuter<byte>.Inner);
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }

    // The same closed type twice: its one buffer holds the later value
    [GpuKernel]
    public static void SameClosedTypeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericCell<byte>);
        first.Write = true;
        first.Lane = lane;
        first.Input = 100 + lane;
        int bad = first.Cell;
        Gpu.SyncThreads();

        var second = default(SharedGenericCell<byte>);
        second.Write = true;
        second.Lane = lane;
        second.Input = 200 + lane;
        bad += second.Cell;
        Gpu.SyncThreads();

        var read = default(SharedGenericCell<byte>);
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }

    // A use inside a use: sink.Stored = r.Cell runs the getter of r in the scope of its own closed type, then the setter
    // of sink in its own. Both are byte, so r.Cell reads what w wrote
    [GpuKernel]
    public static void NestedUseSameClosedTypeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var w = default(SharedGenericCell<byte>);
        w.Write = true;
        w.Lane = lane;
        w.Input = 100 + lane;
        int bad = w.Cell;
        Gpu.SyncThreads();

        var r = default(SharedGenericCell<byte>);
        r.Lane = lane;
        var sink = default(SharedGenericCell<byte>);
        sink.Lane = lane;
        sink.Write = true;
        sink.Stored = r.Cell;
        Gpu.SyncThreads();

        var q = default(SharedGenericCell<byte>);
        q.Lane = lane;
        q.Stored = 0;
        output[lane] = q.Output + bad;
    }

    // r is a short cell, which wrote 200 + lane; sink is a byte cell that stores what r reads
    [GpuKernel]
    public static void NestedUseOtherClosedTypeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var w = default(SharedGenericCell<byte>);
        w.Write = true;
        w.Lane = lane;
        w.Input = 100 + lane;
        int bad = w.Cell;
        Gpu.SyncThreads();

        var w2 = default(SharedGenericCell<short>);
        w2.Write = true;
        w2.Lane = lane;
        w2.Input = 200 + lane;
        bad += w2.Cell;
        Gpu.SyncThreads();

        var r = default(SharedGenericCell<short>);
        r.Lane = lane;
        var sink = default(SharedGenericCell<byte>);
        sink.Lane = lane;
        sink.Write = true;
        sink.Stored = r.Cell;
        Gpu.SyncThreads();

        var q = default(SharedGenericCell<byte>);
        q.Lane = lane;
        q.Stored = 0;
        output[lane] = q.Output + bad;
    }

    // A device function without a barrier reads the getter of the same closed type that the kernel wrote through
    [GpuDeviceFunction]
    public static int ReadCellInDeviceFunction(int lane)
    {
        var r = default(SharedGenericCell<byte>);
        r.Lane = lane;
        return r.Cell;
    }

    [GpuKernel]
    public static void DeviceFunctionUseKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var w = default(SharedGenericCell<byte>);
        w.Write = true;
        w.Lane = lane;
        w.Input = 100 + lane;
        int bad = w.Cell;
        Gpu.SyncThreads();

        output[lane] = ReadCellInDeviceFunction(lane) + bad;
    }

    // An object initializer runs the setter inside the creation
    [GpuKernel]
    public static unsafe void ObjectInitializerFormKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericForms<byte>);
        first.Lane = lane;
        first = new SharedGenericForms<byte> { Lane = lane, Stored = 100 + lane };
        Gpu.SyncThreads();

        var second = default(SharedGenericForms<short>);
        second.Lane = lane;
        second = new SharedGenericForms<short> { Lane = lane, Stored = 200 + lane };
        Gpu.SyncThreads();

        var read = default(SharedGenericForms<byte>);
        read.Lane = lane;
        output[lane] = read.Stored + read.Plain - (lane * 2);
    }

    // A with expression runs the setter inside itself
    [GpuKernel]
    public static unsafe void WithFormKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericForms<byte>);
        first.Lane = lane;
        first = first with { Stored = 100 + lane };
        Gpu.SyncThreads();

        var second = default(SharedGenericForms<short>);
        second.Lane = lane;
        second = second with { Stored = 200 + lane };
        Gpu.SyncThreads();

        var read = default(SharedGenericForms<byte>);
        read.Lane = lane;
        output[lane] = read.Stored + read.Plain - (lane * 2);
    }

    // A nested initializer runs the setter of a field of the created struct
    [GpuKernel]
    public static unsafe void NestedInitializerFormKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericForms<byte>);
        first.Lane = lane;
        first = new SharedGenericFormsHolder<byte> { Inner = { Lane = lane, Stored = 100 + lane } }.Inner;
        Gpu.SyncThreads();

        var second = default(SharedGenericForms<short>);
        second.Lane = lane;
        second = new SharedGenericFormsHolder<short> { Inner = { Lane = lane, Stored = 200 + lane } }.Inner;
        Gpu.SyncThreads();

        var read = default(SharedGenericForms<byte>);
        read.Lane = lane;
        output[lane] = read.Stored + read.Plain - (lane * 2);
    }

    // A property that returns by reference is an assignment target
    [GpuKernel]
    public static unsafe void RefPropertyFormKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericForms<byte>);
        first.Lane = lane;
        first.Slot = 100 + lane;
        Gpu.SyncThreads();

        var second = default(SharedGenericForms<short>);
        second.Lane = lane;
        second.Slot = 200 + lane;
        Gpu.SyncThreads();

        var read = default(SharedGenericForms<byte>);
        read.Lane = lane;
        output[lane] = read.Stored + read.Plain - (lane * 2);
    }

    // and a ref argument
    [GpuKernel]
    public static unsafe void RefArgumentFormKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericForms<byte>);
        first.Lane = lane;
        SetSlot(ref first.Slot, 100 + lane);
        Gpu.SyncThreads();

        var second = default(SharedGenericForms<short>);
        second.Lane = lane;
        SetSlot(ref second.Slot, 200 + lane);
        Gpu.SyncThreads();

        var read = default(SharedGenericForms<byte>);
        read.Lane = lane;
        output[lane] = read.Stored + read.Plain - (lane * 2);
    }

    // A property that returns the SharedMemory<T> itself
    [GpuKernel]
    public static unsafe void RefLikePropertyFormKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericForms<byte>);
        first.Lane = lane;
        first.Buffer[lane] = 100 + lane;
        Gpu.SyncThreads();

        var second = default(SharedGenericForms<short>);
        second.Lane = lane;
        second.Buffer[lane] = 200 + lane;
        Gpu.SyncThreads();

        var read = default(SharedGenericForms<byte>);
        read.Lane = lane;
        output[lane] = read.Stored + read.Plain - (lane * 2);
    }

    // A pointer, which C# takes as no type argument
    [GpuKernel]
    public static unsafe void PointerPropertyFormKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericForms<byte>);
        first.Lane = lane;
        *first.Pointer = 100 + lane;
        Gpu.SyncThreads();

        var second = default(SharedGenericForms<short>);
        second.Lane = lane;
        *second.Pointer = 200 + lane;
        Gpu.SyncThreads();

        var read = default(SharedGenericForms<byte>);
        read.Lane = lane;
        output[lane] = read.Stored + read.Plain - (lane * 2);
    }

    // A constructor that uses a setter, called in a device function without a barrier
    [GpuKernel]
    public static unsafe void ConstructorSetterFormKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericForms<byte>);
        first.Lane = lane;
        SharedGenericFormsCreation.CreateOfByte(lane, 100 + lane);
        Gpu.SyncThreads();

        var second = default(SharedGenericForms<short>);
        second.Lane = lane;
        SharedGenericFormsCreation.CreateOfShort(lane, 200 + lane);
        Gpu.SyncThreads();

        var read = default(SharedGenericForms<byte>);
        read.Lane = lane;
        output[lane] = read.Stored + read.Plain - (lane * 2);
    }

    // The read forms: each gives the value that the setter of the same closed type stored
    [GpuKernel]
    public static unsafe void ReadFormsKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericForms<byte>);
        first.Lane = lane;
        first.Stored = 100 + lane;
        Gpu.SyncThreads();

        var second = default(SharedGenericForms<short>);
        second.Lane = lane;
        second.Stored = 200 + lane;
        Gpu.SyncThreads();

        var read = default(SharedGenericForms<byte>);
        read.Lane = lane;
        int expected = 100 + lane;
        bool same = read.Slot == expected && read.ReadOnlySlot == expected && *read.Pointer == expected &&
                    read.Buffer[lane] == expected;
        output[lane] = same ? expected : -1;
    }

    // A partial property: the code is in the implementing declaration
    [GpuKernel]
    public static void PartialMembersKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericPartialForms<byte>);
        first.Lane = lane;
        first.Stored = 50 + lane;
        Gpu.SyncThreads();
        first.Stored += 50;
        Gpu.SyncThreads();

        var second = default(SharedGenericPartialForms<short>);
        second.Lane = lane;
        second.Stored = 200 + lane;
        Gpu.SyncThreads();

        output[lane] = first.Stored;
    }

    // A pointer property written by the expression body of a void method and of a void local function
    [GpuKernel]
    public static unsafe void PointerStatementBodyKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        int value = 100 + lane;
        int other = 200 + lane;
        var first = default(SharedGenericPartialForms<byte>);
        first.Lane = lane;
        // An incrementor takes a call but no cast
        for (var i = 0; i < 1; i++, first.Source = &value)
        {
        }

        SetSource(first, first.Source);
        Gpu.SyncThreads();

        SetOther(lane, &other);
        Gpu.SyncThreads();

        output[lane] = *first.Source;

        static void SetOther(int lane, int* source)
        {
            var second = default(SharedGenericPartialForms<short>);
            second.Lane = lane;
            Set(second, source);

            static void Set(SharedGenericPartialForms<short> cell, int* source) => cell.Source = source;
        }
    }

    // Assignments behind ?. in the head of a for
    [GpuKernel]
    public static void ConditionalInForHeadKernel(SharedGenericPartialForms<byte>[] cells, int[] output)
    {
        int lane = ThreadIndex.X;
        int i = 0;
        // Not a discard: the generated head must not assign to it
        int? _ = 1000;
        for (cells?[lane].Stored = 50 + lane; i < 1; i++, cells?[lane].Stored = 100 + lane)
        {
        }

        Gpu.SyncThreads();

        var second = default(SharedGenericPartialForms<short>);
        second.Lane = lane;
        second.Stored = 200 + lane;
        Gpu.SyncThreads();

        output[lane] = cells[lane].Stored + (_ ?? 0);
    }

    [GpuDeviceFunction]
    public static unsafe void SetSource(SharedGenericPartialForms<byte> cell, int* source) => cell.Source = source;

    [GpuDeviceFunction]
    public static void SetSlot(ref int slot, int value) => slot = value;

    // A non-generic struct: one buffer per declaration, as before
    [GpuKernel]
    public static void NonGenericKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var write = default(SharedPlainCell);
        write.Write = true;
        write.Lane = lane;
        write.Input = 100 + lane;
        int bad = write.Cell;
        Gpu.SyncThreads();

        var read = default(SharedPlainCell);
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }

    [GpuKernel]
    public static void EmptyBagKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericBag<byte>);
        first.Stored = 0;
        var second = default(SharedGenericBag<short>);
        second.Stored = 200 + lane;
        Gpu.SyncThreads();

        SharedGenericBag<byte> created = [];
        Gpu.SyncThreads();

        var read = default(SharedGenericBag<byte>);
        output[lane] = read.Stored + created.Added;
    }

    [GpuKernel]
    public static void CreationBagKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericBag<byte>);
        first.Stored = 0;
        var second = default(SharedGenericBag<short>);
        second.Stored = 200 + lane;
        Gpu.SyncThreads();

        SharedGenericBag<byte> created = new();
        Gpu.SyncThreads();

        var read = default(SharedGenericBag<byte>);
        output[lane] = read.Stored + created.Added;
    }
}
