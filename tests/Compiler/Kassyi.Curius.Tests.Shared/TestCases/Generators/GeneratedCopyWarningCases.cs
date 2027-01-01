using System;
using System.Diagnostics.CodeAnalysis;
using Kassyi.Curius.Core;

namespace GeneratedCopyWarningCases;

public static class Members
{
    [Obsolete("old")] public const int Old = 3;
    [Obsolete("old", true)] public const int OldError = 4;
    [Experimental("CASE001")] public const int New = 5;
    [Experimental("CASE005")] public const int Configured = 6;
}

[Experimental("CASE001")] public struct NewCell { public int V; }

[Obsolete("old", true)] public struct OldCell { public int V; }

// A pragma around the declarations: a copy for the static constructor, one for the race check, state machines
#pragma warning disable CS0618, CASE001
public static partial class PragmaFunctions
{
    static PragmaFunctions() { }
    [GpuDeviceFunction] public static int Plain(int x) => x + Members.Old + Members.New;
    [GpuDeviceFunction] public static int ReadsArray(int[] a) => a[0] + Members.Old + Members.New;
    [GpuDeviceFunction] public static int Waits(int x) { Gpu.SyncThreads(); return x + Members.Old + Members.New; }
}

public static partial class PragmaKernels
{
    [GpuKernel]
    public static void Run(int[] o, int[] a)
    {
        Gpu.SyncThreads();
        o[0] = PragmaFunctions.Plain(1) + PragmaFunctions.ReadsArray(a) + Members.Old + Members.New;
        o[1] = PragmaFunctions.Waits(1);
    }
}
#pragma warning restore 618, CASE001

// The attribute of the method, and locals of such types that a frame holds
public static partial class AttributeFunctions
{
    static AttributeFunctions() { }
    [Experimental("CASE002")] [GpuDeviceFunction] public static int NewPlain(int x) => x + Members.New;
    [Experimental("CASE002")] [GpuDeviceFunction]
    public static int NewWaits(int x) { var c = new NewCell { V = x }; Gpu.SyncThreads(); return c.V + Members.New; }

    [Obsolete] [GpuDeviceFunction] public static int OldPlain(int x) => x + Members.OldError;
    [Obsolete("use another", DiagnosticId = "CASE003")] [GpuDeviceFunction]
    public static int OldWaits(int x) { var c = new OldCell { V = x }; Gpu.SyncThreads(); return c.V + Members.OldError; }
}

public static partial class AttributeKernels
{
    // Only the calls are silenced; the frames of the callees are fields of the kernel's context
    [GpuKernel]
    public static void Calls(int[] o)
    {
#pragma warning disable CS0612, CASE002, CASE003
        o[0] = AttributeFunctions.NewPlain(1) + AttributeFunctions.OldPlain(1);
        o[1] = AttributeFunctions.NewWaits(1);
        o[2] = AttributeFunctions.OldWaits(1);
#pragma warning restore CS0612, CASE002, CASE003
    }

    [Experimental("CASE004")] [GpuKernel]
    public static void New(int[] o) { var c = new NewCell { V = 1 }; Gpu.SyncThreads(); o[0] = c.V + Members.New; }

    [Obsolete("old", true)] [GpuKernel]
    public static void Old(int[] o) { var c = new OldCell { V = 1 }; Gpu.SyncThreads(); o[0] = c.V + Members.OldError; }
}

// Every warning disabled, one of them restored
#pragma warning disable
#pragma warning restore CS0168
public static partial class AllButOne
{
    static AllButOne() { }
    [GpuDeviceFunction]
    public static int Plain(int x) { int unusedInAllButOne; return x + Members.Old + Members.New; }
}
#pragma warning restore

// Two types that each hold copies, one derived from the other
public partial class HolderBase
{
    private static readonly int s_base = Environment.ProcessorCount;
    static HolderBase() { }
    [GpuDeviceFunction] public static int OfBase(int x) => x + 1;
}

public partial class HolderDerived : HolderBase
{
    private static readonly int s_derived = Environment.ProcessorCount;
    static HolderDerived() { }
    [GpuDeviceFunction] public static int OfDerived(int x) => OfBase(x) + 1;
}

// Silenced by the configuration of this file alone
public static partial class SilencedByConfiguration
{
    static SilencedByConfiguration() { }
    [GpuDeviceFunction] public static int Plain(int x) => x + Members.Configured;
    [GpuDeviceFunction] public static int Waits(int x) { Gpu.SyncThreads(); return x + Members.Configured; }
}

// Nothing is silenced here, after all the regions above
public static partial class NotSilenced
{
    static NotSilenced() { }
    [GpuDeviceFunction] public static int Plain(int x) => x + Members.Old;
}

// The first function is silenced, the second one of the same file is not
public static partial class FirstSilenced
{
    static FirstSilenced() { }
#pragma warning disable CS0618
    [GpuDeviceFunction] public static int First(int x) => x + Members.Old;
#pragma warning restore CS0618
    [GpuDeviceFunction] public static int Second(int x) => x + Members.Old;
}

// A generic device function gets no copy (CURI0123), so nothing may call one
public static partial class GenericFunctions
{
    static GenericFunctions() { }
    [GpuDeviceFunction] public static T Pick<T>(T a, T b, bool first) => first ? a : b;
}

public static partial class GenericKernels
{
    [GpuKernel] public static void Run(int[] o) { o[0] = GenericFunctions.Pick(1, 2, true); }
}
