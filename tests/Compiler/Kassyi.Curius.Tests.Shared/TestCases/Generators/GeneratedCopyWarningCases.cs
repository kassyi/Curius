using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;
using static GeneratedCopyWarningCases.NewConstants;

namespace GeneratedCopyWarningCases;

public static class Members
{
    [Obsolete("old")] public const int Old = 3;
    [Obsolete("old", true)] public const int OldError = 4;
    [Experimental("CASE001")] public const int New = 5;
}

[Experimental("CASE001")] public struct NewCell { public int V; }

public struct ConfiguredCell
{
    public int V;
    [Experimental("CASE005")] public ConfiguredCell(int v) => V = v;
}

[Experimental("CASE005")] public static class NewConstants { public const int FromNewClass = 7; }

[Experimental("CASE005")] public class NewBase { protected const int FromNewBase = 8; }

// Each place that silences a use: around the type, around a signature, around a statement
#pragma warning disable CS0618, CASE001
public static partial class AroundType
{
    static AroundType() { }
    [GpuDeviceFunction] public static int Plain(int x) => x + Members.Old + Members.New;
    [GpuKernel] public static void Run(int[] o) { o[0] = Plain(1); }
}
#pragma warning restore 618, CASE001

public static partial class AroundParts
{
    static AroundParts() { }

#pragma warning disable CASE001
    [GpuDeviceFunction] public static int Signature(NewCell cell)
#pragma warning restore CASE001
    {
        return cell.V + 1;
    }

    [GpuDeviceFunction]
    public static int Statement(int x)
    {
#line 1000 "elsewhere.cs"
#pragma warning disable
#nullable disable
        string text = null;
        x += Members.Old + Members.New;
#nullable restore
#pragma warning restore
#line default
        // Only this use warns, in this file
        x += Members.Old;
        return x;
    }
}

// The attribute of the method silences the uses in it
public static partial class Attributes
{
    static Attributes() { }
    [Experimental("CASE002")] [GpuDeviceFunction] public static int New(int x) => x + Members.New;
    [Obsolete] [GpuDeviceFunction] public static int Old(int x) => x + Members.OldError;
    [Obsolete("use \"New\"", DiagnosticId = "CASE003")] [GpuDeviceFunction]
    public static int OldWithId(int x) => x + Members.OldError;

    [GpuDeviceFunction]
    public static int Calls(int x)
    {
#pragma warning disable CS0612, CASE002, CASE003
        return New(x) + Old(x) + OldWithId(x);
#pragma warning restore CS0612, CASE002, CASE003
    }

    // A copy for the race check keeps the directives, so the copies that it calls must be obsolete in the same way
    [GpuDeviceFunction]
    public static int ReadCalls(int[] a)
    {
#pragma warning disable CS0612, CASE003
        return a[0] + Old(1) + OldWithId(1);
#pragma warning restore CS0612, CASE003
    }
}

// The configuration of this file silences CASE005. The user's code names no experimental type here, the copies do
public static partial class SilencedByConfiguration
{
    static SilencedByConfiguration() { }
    [GpuDeviceFunction] public static int UsingStatic(int x) => x + FromNewClass;
    [GpuDeviceFunction] public static int Constructor(int x) => new ConfiguredCell(x).V;
}

public partial class SilencedInDerived : NewBase
{
    static SilencedInDerived() { }
    [GpuDeviceFunction] public static int Inherited(int x) => x + FromNewBase;
}

// The attributes of the parameters that C# reads at the call and in the body
public static partial class ParameterAttributes
{
    static ParameterAttributes() { }
    [GpuDeviceFunction] public static int Add(int a, [Optional, DefaultParameterValue(7)] int b) => a + b;
    [GpuDeviceFunction] public static ref int Pick([UnscopedRef] out int a) { a = 4; return ref a; }
    [GpuDeviceFunction] public static int Omits(int x) => Add(x) + Pick(out x);

    // Copies for the race check: [Optional] is kept there as well
    [GpuDeviceFunction]
    public static int Read(int[] a, [Optional, DefaultParameterValue(1)] int i) => a[i];
    [GpuDeviceFunction] public static int ReadOmits(int[] a) => Read(a);
}

// Types that each hold copies, one derived from the other. The array readers are copied for the race check
public partial class HolderBase
{
    static HolderBase() { }
    [GpuDeviceFunction] public static int OfBase(int[] a) => a[0];
    [GpuDeviceFunction] public static int PlainOfBase(int x) => x + 1;
}

public partial class HolderDerived : HolderBase
{
    static HolderDerived() { }
    [GpuDeviceFunction] public static int OfDerived(int[] a) => a[1];
    [GpuDeviceFunction] public static int PlainOfDerived(int x) => x + 2;
}

public partial interface IHolderBase
{
    static IHolderBase() { }
    [GpuDeviceFunction] static int OfBase(int[] a) => a[0];
}

public partial interface IHolderDerived : IHolderBase
{
    static IHolderDerived() { }
    [GpuDeviceFunction] static int OfDerived(int[] a) => a[1];
}

// An attribute of a function that is copied for the race check, and a call in a condition that is split into states
public static partial class ConditionFunctions
{
    [Experimental("CASE004")] [GpuDeviceFunction] public static int Read(int[] a, int i) => a[i];
}

public static partial class ConditionKernels
{
    [GpuKernel]
    public static void Run(int[] o, int[] a)
    {
        var i = 0;
#pragma warning disable CASE004
        while (ConditionFunctions.Read(a, i) > 0)
#pragma warning restore CASE004
        {
            Gpu.SyncThreads();
            i++;
        }
        o[0] = i;
    }
}

// The warnings are disabled around the first function only: the copy of the second, for the race check, still warns
public static partial class NotSilenced
{
    static NotSilenced() { }
    [GpuDeviceFunction] public static int First(int x) => x + Members.Old;
    [GpuDeviceFunction] public static int Second(int[] a) { int unusedInSecond; return a[0] + Members.Old; }
}

// A generic device function gets no copy (CURI0123), so nothing may call one
public static partial class GenericFunctions
{
    static GenericFunctions() { }
    [GpuDeviceFunction] public static T Pick<T>(T a, T b, bool first) => first ? a : b;
    [GpuKernel] public static void Run(int[] o) { o[0] = Pick(1, 2, true); }
}

// Another type calls the user's method, and no forwarding method is written
public static partial class OtherType
{
    [GpuDeviceFunction] public static int Calls(int[] a) => a[0] + AroundParts.Statement(1);
}
