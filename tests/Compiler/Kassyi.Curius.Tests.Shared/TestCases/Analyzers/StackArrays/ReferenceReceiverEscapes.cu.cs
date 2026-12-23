using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers.StackArrays;

public struct ReceiverHolder
{
    public int[] Items;
    public int First;
}

public static partial class ReferenceReceiverExtensions
{
    [GpuDeviceFunction]
    public static ref int Self(this ref int x) => ref x;

    [GpuDeviceFunction]
    public static ref readonly int SelfIn(this in int x) => ref x;

    [GpuDeviceFunction]
    public static ref readonly int Pass(in int x) => ref x;

    [GpuDeviceFunction]
    public static int Twice(this in int x) => x * 2;

    [GpuDeviceFunction]
    public static ReceiverHolder Wrap(this in int x, int[] items) => new ReceiverHolder { Items = items, First = x };

    extension(ref int x)
    {
        [GpuDeviceFunction]
        public ref int BlockSelf() => ref x;
    }
}

// A call that takes an element of a stack array by reference without a keyword, and may return that reference
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static partial class ReferenceReceiverEscapeKernels
{
    [GpuDeviceFunction]
    public static ref int RefReceiver()
    {
        int[] a = new int[4];
        return ref a[0].Self();
    }

    [GpuDeviceFunction]
    public static ref readonly int InReceiver()
    {
        int[] a = new int[4];
        return ref a[0].SelfIn();
    }

    [GpuDeviceFunction]
    public static ref readonly int InArgument()
    {
        int[] a = new int[4];
        return ref ReferenceReceiverExtensions.Pass(a[0]);
    }

    [GpuDeviceFunction]
    public static ref int BlockReceiver()
    {
        int[] a = new int[4];
        return ref a[0].BlockSelf();
    }

    // The array of the caller lives on, a value holds no address, and a struct of an array holds the array it is given
    [GpuDeviceFunction]
    public static ref int CallerArray(int[] a) => ref a[0].Self();

    [GpuDeviceFunction]
    public static int ValueOfReceiver()
    {
        int[] a = new int[4];
        return a[0].Self() + a[1].Twice();
    }

    [GpuDeviceFunction]
    public static ReceiverHolder HolderOfCallerArray(int[] items)
    {
        int[] a = new int[4];
        return a[0].Wrap(items);
    }

    [GpuKernel]
    public static void ReceiverKernel(int[] o)
    {
        o[0] = RefReceiver() + InReceiver() + InArgument() + BlockReceiver() + CallerArray(o) + ValueOfReceiver() +
               HolderOfCallerArray(o).First;
    }
}

// Structs that hold an address, by themselves and through a field of a struct type
public unsafe struct AddressHolder
{
    public int* Address;
}

public struct AddressHolderOwner
{
    public int Count;
    public AddressHolder Inner;
}

public static partial class ReferenceReceiverExtensions
{
    [GpuDeviceFunction]
    public static unsafe AddressHolder Hold(this ref int x)
    {
        fixed (int* address = &x)
        {
            return new AddressHolder { Address = address };
        }
    }

    [GpuDeviceFunction]
    public static AddressHolderOwner Own(this ref int x) => new AddressHolderOwner { Count = 1, Inner = x.Hold() };
}

public static partial class ReferenceReceiverEscapeKernels
{
    [GpuDeviceFunction]
    public static AddressHolder HolderOfElement()
    {
        int[] a = new int[4];
        return a[0].Hold();
    }

    [GpuDeviceFunction]
    public static AddressHolderOwner OwnerOfElement()
    {
        int[] a = new int[4];
        return a[0].Own();
    }

    [GpuDeviceFunction]
    public static AddressHolderOwner OwnerOfCallerElement(int[] a) => a[0].Own();
}
