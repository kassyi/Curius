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
        public int Value;
        public double Wide;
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
}
