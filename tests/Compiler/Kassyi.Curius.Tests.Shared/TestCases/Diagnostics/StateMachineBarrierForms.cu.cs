using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// The CPU state machine moves a local that lives across a barrier into a context struct, and flattens a switch with a
// barrier in a section into labels. A constant-size local array keeps its elements in the context struct. A switch on a
// Nullable value has no translation there yet: it is reported as CURI0003 naming the form; the CUDA dialect and the
// Stack barrier model translate it.
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class StateMachineBarrierFormsKernels
{
    [GpuKernel]
    public static void TupleArrayAcrossBarrier(int[] o)
    {
        int tid = ThreadIndex.X;
        var arr = new (int, int)[3];
        arr[0].Item1 = tid;
        Gpu.SyncThreads();
        o[tid] = arr[0].Item1;
    }

    [GpuKernel]
    public static void IntArrayAcrossBarrier(int[] o)
    {
        int tid = ThreadIndex.X;
        int[] arr = new int[3];
        arr[0] = tid;
        Gpu.SyncThreads();
        o[tid] = arr[0];
    }

    // Declared after the last barrier: a local of one state, written as a stack array
    [GpuKernel]
    public static void ArrayAfterTheBarrier(int[] o)
    {
        int tid = ThreadIndex.X;
        Gpu.SyncThreads();
        int[] arr = new int[3];
        arr[0] = tid;
        o[tid] = arr[0];
    }

    [GpuKernel]
    public static void NullableSwitchAcrossBarrier(int[] a, int[] o)
    {
        int tid = ThreadIndex.X;
        int? value = a[tid] > 0 ? a[tid] : null;
        switch (value)
        {
            case 1:
                Gpu.SyncThreads();
                o[tid] = 10;
                break;
            case null:
                o[tid] = -1;
                break;
            default:
                o[tid] = 0;
                break;
        }
    }

    // A switch on a plain int with the same barrier is flattened
    [GpuKernel]
    public static void IntSwitchAcrossBarrier(int[] a, int[] o)
    {
        int tid = ThreadIndex.X;
        switch (a[tid])
        {
            case 1:
                Gpu.SyncThreads();
                o[tid] = 10;
                break;
            default:
                o[tid] = 0;
                break;
        }
    }

    // A Nullable switch without a barrier is not flattened and is translated
    [GpuKernel]
    public static void NullableSwitchWithoutBarrier(int[] a, int[] o)
    {
        int tid = ThreadIndex.X;
        int? value = a[tid] > 0 ? a[tid] : null;
        switch (value)
        {
            case 1:
                o[tid] = 10;
                break;
            case null:
                o[tid] = -1;
                break;
        }

        Gpu.SyncThreads();
    }

    // The operator converts the struct to an int?, which is what the switch dispatches on
    [GpuKernel]
    public static void SwitchConvertedToNullableAcrossBarrier(int[] a, int[] o)
    {
        int tid = ThreadIndex.X;
        var value = new ConvertsToNullableInt { Value = a[tid] };
        switch (value)
        {
            case 1:
                Gpu.SyncThreads();
                o[tid] = 10;
                break;
            case null:
                o[tid] = -1;
                break;
        }
    }

    [GpuDeviceFunction]
    private static int Wait(int value)
    {
        Gpu.SyncThreads();
        return value + 1;
    }

    // The switch is reported, and the using in its section adds no error to it. Without the model it runs on stacks
    [GpuKernel(CpuExecutionModel.StateMachine)]
    public static void UsingInNullableSwitch(int[] a, int[] o)
    {
        int tid = ThreadIndex.X;
        int? value = a[tid] > 0 ? a[tid] : null;
        switch (value)
        {
            case 1:
                {
                    using BarrierFormResource first = new BarrierFormResource { Log = o, Value = 1 },
                        second = new BarrierFormResource { Log = o, Value = Wait(first.Value) };
                    o[tid] = second.Value;
                    break;
                }
            default:
                o[tid] = 0;
                break;
        }
    }
}

public struct BarrierFormResource : System.IDisposable
{
    public int[] Log;
    public int Value;

    public void Dispose() => Log[0] = Value;
}

public struct ConvertsToNullableInt
{
    public int Value;

    public static implicit operator int?(ConvertsToNullableInt source) => source.Value > 0 ? source.Value : null;
}
