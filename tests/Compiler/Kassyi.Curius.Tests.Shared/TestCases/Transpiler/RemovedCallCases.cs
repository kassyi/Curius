#define FILE_ON
#undef UNDEFINED_HERE
#if NEVER_ACTIVE
#define INACTIVE_DEFINE
#endif
using System.Diagnostics;
using Kassyi.Curius.Core;

namespace RemovedCallCase;

// Parsed with the preprocessor symbols OPTION_ON and UNDEFINED_HERE (RemovedCallsTests)
public static partial class RemovedCallOps
{
    [Conditional("NEVER_DEFINED")]
    public static void Never()
    {
    }

    [Conditional("OPTION_ON")]
    public static void OptionOn()
    {
    }

    [Conditional("UNDEFINED_HERE")]
    public static void UndefinedHere()
    {
    }

    [Conditional("FILE_ON")]
    public static void FileOn()
    {
    }

    [Conditional("INACTIVE_DEFINE")]
    public static void InactiveDefine()
    {
    }

    [Conditional("NEVER_DEFINED")]
    [Conditional("OPTION_ON")]
    public static void Either()
    {
    }

    static partial void NoImplementation();

    static partial void WithImplementation();

    static partial void WithImplementation()
    {
    }

    public static void Plain()
    {
    }

    [GpuDeviceFunction]
    [Conditional("NEVER_DEFINED")]
    public static void Trace(int value)
    {
    }

    public static void CallsNever() => Never();

    public static void CallsOptionOn() => OptionOn();

    public static void CallsUndefinedHere() => UndefinedHere();

    public static void CallsFileOn() => FileOn();

    public static void CallsInactiveDefine() => InactiveDefine();

    public static void CallsEither() => Either();

    public static void CallsNoImplementation() => NoImplementation();

    public static void CallsWithImplementation() => WithImplementation();

    public static void CallsPlain() => Plain();

    // DEBUG is not among the symbols
    public static void CallsDebugAssert() => Debug.Assert(true);

    [GpuDeviceFunction]
    public static int BumpAfterBarrier(int[] data, int i)
    {
        Gpu.SyncThreads();
        data[i] += 100;
        return data[i];
    }

    // Suspends only through the argument of a removed call, so it does not suspend
    [GpuDeviceFunction]
    public static void CallsOnlyRemovedBarrier(int[] data, int i) => Trace(BumpAfterBarrier(data, i));

    // A warp shuffle splits the state machine; here it is only the argument of a removed call
    [GpuDeviceFunction]
    public static void ShufflesOnlyInRemovedCall(int value) => Trace(Warp.ShuffleXorSync(0xFFFFFFFFu, value, 1));

    [GpuKernel]
    public static void SplitArgumentsKernel(int[] data)
    {
        int i = ThreadIndex.X;
        void Local(int value) => Trace(BumpAfterBarrier(data, value));

        Trace(BumpAfterBarrier(data, i));
        Trace(Warp.ShuffleXorSync(0xFFFFFFFFu, data[i], 1));
        for (int k = 0; k < 2; k++, Trace(BumpAfterBarrier(data, i)))
        {
            data[i] += 1;
        }

        Local(i);
    }

    [GpuDeviceFunction]
    public static int Assign(out int target, int value)
    {
        target = value;
        return value;
    }

    public static void CallsNeverThroughAccess(RemovedCallTarget? target) => target?.Never(1);

    public static void CallsOptionOnThroughAccess(RemovedCallTarget? target) => target?.OptionOn(1);

    public static void CallsNeverThroughNestedAccess(RemovedCallHolder? holder) => holder?.Target?.Never(1);

    public static void CallsOptionOnThroughNestedAccess(RemovedCallHolder? holder) => holder?.Target?.OptionOn(1);

    [GpuDeviceFunction]
    public static void CallsOnlyRemovedBarrierThroughAccess(RemovedCallTarget? target, int[] data, int i) =>
        target?.Never(BumpAfterBarrier(data, i));

    [GpuDeviceFunction]
    public static void CallsKeptBarrierThroughAccess(RemovedCallTarget? target, int[] data, int i) =>
        target?.OptionOn(BumpAfterBarrier(data, i));

    // The variable stays declared where code that runs uses it, and only there
    [GpuDeviceFunction]
    public static void DeclaresVariables(int[] data, RemovedCallTarget? target)
    {
        Trace(Assign(out int used, 1));
        used = 2;
        target?.Never(Assign(out var conditional, 1));
        conditional = 3;
        Trace(Assign(out int unused, 1));
        Trace(Assign(out int onlyRemoved, 1));
        Trace(onlyRemoved);
        int i;
        for (Trace(Assign(out int loop, 1)), i = 0; i < 2; i++)
        {
            loop = i;
            data[i] = loop + used + conditional;
        }

        switch (i)
        {
            case 0:
                Trace(Assign(out int shared, 1));
                break;
            default:
                shared = 4;
                data[i] = shared;
                break;
        }
    }
}

public partial struct RemovedCallTarget
{
    public int Value;

    [GpuDeviceFunction]
    [Conditional("NEVER_DEFINED")]
    public readonly void Never(int value)
    {
    }

    [GpuDeviceFunction]
    [Conditional("OPTION_ON")]
    public readonly void OptionOn(int value)
    {
    }
}

public struct RemovedCallHolder
{
    public RemovedCallTarget? Target;
}
