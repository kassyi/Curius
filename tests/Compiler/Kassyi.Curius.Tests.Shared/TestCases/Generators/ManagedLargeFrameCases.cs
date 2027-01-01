#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace ManagedLargeFrameCase;

[InlineArray(2_000)]
public struct Big
{
    public int First;
}

// Functions with locals of 8 KB, which the .NET JIT must not inline into the frame of a recursive caller
public static partial class Functions
{
    [GpuDeviceFunction]
    public static int Large(int n)
    {
        Big b = default;
        return b[n];
    }

    [GpuDeviceFunction]
    public static int Small(int n) => n + 1;

    [GpuDeviceFunction]
    public static int CallsLarge(int n) => Large(n) + 1;

    [GpuDeviceFunction]
    public static int Recursive(int n)
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        int LargeLocal(int k)
        {
            Big b = default;
            return b[k];
        }

        int SmallLocal(int k) => k + 1;
        return n == 0 ? 0 : LargeLocal(n) + SmallLocal(n) + CallsLarge(n) + Small(n) + Recursive(n - 1);
    }

    [GpuKernel]
    public static void RunKernel(int[] a) => a[0] = Recursive(a[0]);
}
