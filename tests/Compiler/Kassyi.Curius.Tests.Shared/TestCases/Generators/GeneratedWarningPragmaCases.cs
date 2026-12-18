using Kassyi.Curius.Core;

namespace GeneratedWarningPragmaCases;

// One class per row of the table: what a kernel body does with the warning pragmas (a disable, a restore, both) x how
// it names the code x where the body is. Each class also has a kernel after it, whose state machine is the place where
// CS0162 shows

public static partial class DisableCodePlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableCodeBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableCodeDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableCodeDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableCodeStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new DisableCodeStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableCodeStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class DisableCodeStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = DisableCodeStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableCodeStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class DisableBarePlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable 162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableBareBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableBareDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable 162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableBareDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableBareStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new DisableBareStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableBareStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable 162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class DisableBareStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = DisableBareStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableBareStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class DisablePaddedPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable 0162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisablePaddedBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisablePaddedDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable 0162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisablePaddedDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisablePaddedStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new DisablePaddedStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisablePaddedStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable 0162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class DisablePaddedStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = DisablePaddedStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisablePaddedStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class DisableListPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable CS0168, CS0162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableListBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0168, CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableListDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable CS0168, CS0162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableListDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0168, CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableListStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new DisableListStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableListStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable CS0168, CS0162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class DisableListStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = DisableListStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableListStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0168, CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class DisableNoCodesPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableNoCodesBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableNoCodesDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableNoCodesDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableNoCodesStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new DisableNoCodesStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableNoCodesStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class DisableNoCodesStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = DisableNoCodesStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableNoCodesStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class RestoreCodePlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning restore CS0162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreCodeBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreCodeDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning restore CS0162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreCodeDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreCodeStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new RestoreCodeStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreCodeStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning restore CS0162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class RestoreCodeStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = RestoreCodeStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreCodeStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class RestoreBarePlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning restore 162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreBareBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore 162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreBareDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning restore 162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreBareDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore 162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreBareStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new RestoreBareStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreBareStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning restore 162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class RestoreBareStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = RestoreBareStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreBareStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore 162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class RestorePaddedPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning restore 0162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestorePaddedBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore 0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestorePaddedDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning restore 0162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestorePaddedDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore 0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestorePaddedStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new RestorePaddedStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestorePaddedStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning restore 0162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class RestorePaddedStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = RestorePaddedStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestorePaddedStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore 0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class RestoreListPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning restore CS0168, CS0162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreListBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0168, CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreListDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning restore CS0168, CS0162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreListDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0168, CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreListStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new RestoreListStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreListStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning restore CS0168, CS0162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class RestoreListStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = RestoreListStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreListStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0168, CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class RestoreNoCodesPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning restore
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreNoCodesBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreNoCodesDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning restore
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreNoCodesDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreNoCodesStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new RestoreNoCodesStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreNoCodesStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning restore
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class RestoreNoCodesStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = RestoreNoCodesStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreNoCodesStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class PairCodePlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
#pragma warning restore CS0162
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairCodeBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairCodeDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
#pragma warning restore CS0162
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairCodeDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairCodeStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new PairCodeStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairCodeStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
#pragma warning restore CS0162
        return Value * 2;
    }
}

public static partial class PairCodeStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = PairCodeStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairCodeStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class PairBarePlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable 162
        if (false) { o[0] = 3; }
#pragma warning restore 162
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairBareBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 162
            if (false) { o[0] = 3; }
#pragma warning restore 162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairBareDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable 162
        if (false) { o[0] = 3; }
#pragma warning restore 162
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairBareDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 162
            if (false) { o[0] = 3; }
#pragma warning restore 162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairBareStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new PairBareStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairBareStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable 162
        if (false) { o[0] = 3; }
#pragma warning restore 162
        return Value * 2;
    }
}

public static partial class PairBareStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = PairBareStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairBareStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 162
            if (false) { o[0] = 3; }
#pragma warning restore 162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class PairPaddedPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable 0162
        if (false) { o[0] = 3; }
#pragma warning restore 0162
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairPaddedBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 0162
            if (false) { o[0] = 3; }
#pragma warning restore 0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairPaddedDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable 0162
        if (false) { o[0] = 3; }
#pragma warning restore 0162
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairPaddedDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 0162
            if (false) { o[0] = 3; }
#pragma warning restore 0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairPaddedStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new PairPaddedStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairPaddedStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable 0162
        if (false) { o[0] = 3; }
#pragma warning restore 0162
        return Value * 2;
    }
}

public static partial class PairPaddedStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = PairPaddedStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairPaddedStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 0162
            if (false) { o[0] = 3; }
#pragma warning restore 0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class PairListPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable CS0168, CS0162
        if (false) { o[0] = 3; }
#pragma warning restore CS0168, CS0162
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairListBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0168, CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0168, CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairListDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable CS0168, CS0162
        if (false) { o[0] = 3; }
#pragma warning restore CS0168, CS0162
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairListDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0168, CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0168, CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairListStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new PairListStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairListStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable CS0168, CS0162
        if (false) { o[0] = 3; }
#pragma warning restore CS0168, CS0162
        return Value * 2;
    }
}

public static partial class PairListStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = PairListStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairListStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0168, CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0168, CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class PairNoCodesPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable
        if (false) { o[0] = 3; }
#pragma warning restore
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairNoCodesBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
#pragma warning restore
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairNoCodesDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable
        if (false) { o[0] = 3; }
#pragma warning restore
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairNoCodesDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
#pragma warning restore
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairNoCodesStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new PairNoCodesStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairNoCodesStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable
        if (false) { o[0] = 3; }
#pragma warning restore
        return Value * 2;
    }
}

public static partial class PairNoCodesStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = PairNoCodesStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairNoCodesStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
#pragma warning restore
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

// A code outside the five of the generated header: disabled in one body, it still warns in the next one
public static partial class NonHeaderCodeStaysScoped
{
    [GpuKernel]
    public static void First(int[] o)
    {
#pragma warning disable CS0168
        int unusedFirst;
#pragma warning restore CS0168
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void Second(int[] o)
    {
        int unusedSecond;
        o[ThreadIndex.X] = 2;
    }
}
