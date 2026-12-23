using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases;

public static partial class UnalignedReference
{
    public struct Inner
    {
        public byte Low;
        public int Value;
    }

    [InlineArray(3)]
    public struct Cells
    {
        private int _element;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct Packed
    {
        public byte Tag;
        public int Value;
        public Inner Inner;
        public Cells Cells;
        public byte Last;
    }

    // The packed struct has alignment 1 here as well
    public struct Holder
    {
        public int Head;
        public Packed Packed;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct PackedByFour
    {
        public int Head;
        public double Wide;
        public int Value;
    }

    [GpuDeviceFunction]
    public static void AddTo(ref int target, int value) => target += value;

    [GpuDeviceFunction]
    public static void Set(out int target, int value) => target = value;

    [GpuDeviceFunction]
    public static void SetByte(out byte target, int value) => target = (byte)value;

    [GpuDeviceFunction]
    public static void AddWide(ref double target) => target += 1;

    [GpuDeviceFunction]
    public static void AddPacked(ref Packed target) => target.Value += 1;

    [GpuDeviceFunction]
    public static int StoreAndRead(int[] log, in int value)
    {
        log[0] = 1;
        return value;
    }

    [GpuDeviceFunction]
    public static ref int Select(Packed[] data, int i) => ref data[i].Value;

    [GpuKernel]
    public static void ArgumentKernel(Packed[] data, Holder[] holders, int[] log)
    {
        AddTo(ref data[0].Value, 1);
        Set(out data[0].Value, 1);
        AddTo(ref data[0].Inner.Value, 1);
        AddTo(ref data[0].Cells[1], 1);
        AddTo(ref holders[0].Packed.Value, 1);
        log[1] = StoreAndRead(log, in data[0].Value);
        log[2] = StoreAndRead(log, data[0].Value);
    }

    [GpuKernel]
    public static void RefLocalKernel(Packed[] data, int[] log)
    {
        ref int local = ref data[0].Value;
        local = 1;
        ref int chosen = ref log[0] > 0 ? ref log[1] : ref data[1].Value;
        chosen = 2;
        chosen = ref data[2].Value;
        chosen = 3;
    }

    [GpuKernel]
    public static void AtomicKernel(Packed[] data)
    {
        Interlocked.Add(ref data[0].Value, 1);
    }

    [GpuKernel]
    public static void PackedByFourKernel(PackedByFour[] data)
    {
        AddTo(ref data[0].Value, 1);
        AddWide(ref data[0].Wide);
    }

    [GpuKernel]
    public static unsafe void PointerKernel(Packed* data)
    {
        AddTo(ref data->Value, 1);
    }

    // Nothing here has a member at an offset its alignment does not divide
    [GpuKernel]
    public static void AlignedKernel(Packed[] data, Holder[] holders, Inner[] inners)
    {
        SetByte(out data[0].Tag, 1);
        SetByte(out data[0].Inner.Low, 1);
        AddPacked(ref data[0]);
        AddPacked(ref holders[0].Packed);
        AddTo(ref holders[0].Head, 1);
        AddTo(ref inners[0].Value, 1);
        int copy = data[0].Value;
        AddTo(ref copy, 1);
        data[0].Value = copy;
    }

    public struct Operand
    {
        public int Value;

        [GpuOperatorMacro(typeof(UnalignedReference), nameof(AddOperands))]
        public static Operand operator +(in Operand left, in Operand right) => throw new GpuOnlyException();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct PackedOperand
    {
        public byte Tag;
        public Operand Operand;
    }

    [GpuDeviceFunction]
    public static int Add(in int left, int right) => left + right;

    [GpuDeviceFunction]
    public static int Bump(Packed[] data) => data[0].Value += 1;

    [GpuDeviceFunction]
    public static void AddOperands(ref Operand result, in Operand left, in Operand right) =>
        result.Value = left.Value + right.Value;

    // Another operand of the call writes the member, which C# reads in the callee, after it
    [GpuKernel]
    public static void WrittenByAnotherOperandKernel(Packed[] data, int[] log)
    {
        log[0] = Add(in data[0].Value, Bump(data));
        log[1] = Add(data[0].Value, Bump(data));
        log[2] = Add(right: Bump(data), left: in data[0].Value);
        // Nothing is written: a copy is passed
        log[3] = Add(in data[0].Value, data[0].Value + log[4]);
    }

    // The function of an operator macro writes the result through a reference, so an operand is never a copy
    [GpuKernel]
    public static void OperatorOperandKernel(PackedOperand[] operands, int[] log)
    {
        Operand one = default;
        one.Value = 1;
        one = operands[0].Operand + one;
        log[0] = one.Value;
    }

    public struct Flag
    {
        public volatile int Ready;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct PackedFlag
    {
        public byte Tag;
        public Flag Flag;
    }

    [GpuDeviceFunction]
    public static int Poll(in Flag flag) => flag.Ready;

    [GpuDeviceFunction]
    public static ref readonly int Same(in int value) => ref value;

    // The callee reads the writes of another thread, or returns the reference
    [GpuKernel]
    public static void CopyIsVisibleKernel(Packed[] data, PackedFlag[] flags, int[] log)
    {
        log[0] = Poll(in flags[0].Flag);
        log[1] = Same(in data[0].Value);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct Triple
    {
        public int X;
        public int Y;
        public int Z;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct OddSize
    {
        public int First;
        public byte Tag;
    }

    // Aligned in every element of an array parameter; a local has the alignment of the packed struct
    [GpuKernel]
    public static void NaturalOffsetKernel(Triple[] data, OddSize[] odd)
    {
        AddTo(ref data[0].X, 1);
        AddTo(ref data[1].Z, 1);
        Interlocked.Add(ref data[2].Y, 1);
        AddTo(ref odd[1].First, 1);
        Triple local = data[0];
        AddTo(ref local.Y, 1);
        data[0] = local;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public unsafe struct PackedBuffer
    {
        public byte Tag;
        public fixed int Values[4];
    }

    // The elements lie in the packed struct: a fixed-size buffer, and an inline array that a loop refers to
    [GpuKernel]
    public static unsafe void InlineStorageKernel(PackedBuffer[] buffers, Packed[] data, Cells[] cells)
    {
        AddTo(ref buffers[0].Values[1], 1);
        foreach (ref int element in data[0].Cells)
        {
            element += 1;
        }

        foreach (ref int element in cells[0])
        {
            element += 1;
        }
    }
}
