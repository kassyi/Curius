using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace GeneratedCopyWarningCases;

// Every function reads an array, so the race check makes a copy of it

// The attributes of the parameters that C# reads at the call and in the body
public static partial class ParameterAttributes
{
    static ParameterAttributes() { }
    [GpuDeviceFunction]
    public static int Read(int[] a, [Optional, DefaultParameterValue(1)] int i) => a[i];
    [GpuDeviceFunction] public static int ReadOmits(int[] a) => Read(a);
    [GpuDeviceFunction]
    public static ref int Pick(int[] a, [UnscopedRef] out int x) { x = a[0]; return ref x; }
}

// Types that each hold copies, one derived from the other
public partial class HolderBase
{
    static HolderBase() { }
    [GpuDeviceFunction] public static int OfBase(int[] a) => a[0];
}

public partial class HolderDerived : HolderBase
{
    static HolderDerived() { }
    [GpuDeviceFunction] public static int OfDerived(int[] a) => a[1];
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
