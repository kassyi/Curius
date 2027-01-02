#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>A struct whose field another thread may write.</summary>
public partial struct OrderVolatile
{
    /// <summary>The field.</summary>
    public volatile int F;
}

/// <summary>Four elements in the struct itself.</summary>
[InlineArray(4)]
public partial struct OrderArray
{
    /// <summary>The first element.</summary>
    public int E;
}

/// <summary>A struct with a getter that only reads it, and one that writes it.</summary>
public partial struct OrderGetters
{
    /// <summary>The field that the getters use.</summary>
    public int F;

    /// <summary>Gets the field through a reference to it.</summary>
    public int ByReference
    {
        get => LibOrder.Read(ref F);
    }

    /// <summary>Gets 1 and sets the field to 9.</summary>
    public int Writing
    {
        get
        {
            F = 9;
            return 1;
        }
    }
}

/// <summary>
/// Functions whose effects a consumer knows only from their records: what they write, whether they keep their place, and
/// which references they hand on.
/// </summary>
public static unsafe partial class LibOrder
{
    /// <summary>Hands the reference on.</summary>
    [GpuDeviceFunction]
    public static ref int Keep(ref int a) => ref a;

    /// <summary>Hands one of two references on.</summary>
    [GpuDeviceFunction]
    public static ref int Pick(ref int a, ref int b, int n) => ref (n > 0 ? ref b : ref a);

    /// <summary>Hands on a reference to the first element, which a loop finds.</summary>
    [GpuDeviceFunction]
    public static ref readonly int First(ref OrderArray b, ref int z)
    {
        foreach (ref readonly int e in b)
        {
            return ref e;
        }

        return ref z;
    }

    /// <summary>Reads through the reference and keeps nothing.</summary>
    [GpuDeviceFunction]
    public static int Read(ref int a) => a;

    /// <summary>Writes through the reference and keeps nothing.</summary>
    [GpuDeviceFunction]
    public static int Set(ref int a)
    {
        a = 9;
        return 1;
    }

    /// <summary>Writes through a pointer.</summary>
    [GpuDeviceFunction]
    public static int SetPointer(int* p)
    {
        *p = 9;
        return 1;
    }

    /// <summary>Reads a volatile field.</summary>
    [GpuDeviceFunction]
    public static int ReadVolatile(OrderVolatile* p) => p->F;

    /// <summary>Reads a volatile field and writes through the reference.</summary>
    [GpuDeviceFunction]
    public static int CopyVolatile(ref int a, OrderVolatile* p)
    {
        a = p->F;
        return 1;
    }

    /// <summary>Has a loop without a condition.</summary>
    [GpuDeviceFunction]
    public static int Spin(int n)
    {
        while (true)
        {
            if (--n <= 0)
            {
                return 3;
            }
        }
    }
}
