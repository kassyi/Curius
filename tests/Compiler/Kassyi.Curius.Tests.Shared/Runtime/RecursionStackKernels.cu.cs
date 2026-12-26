using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>A disposable that counts its disposals per GPU thread, for the recursive function with a <c>using</c>.</summary>
public struct RecursionDisposeCounter : IDisposable
{
    public int[] Counts;
    public int Slot;

    public void Dispose() => Counts[Slot] = Counts[Slot] + 1;
}

/// <summary>A struct whose member calls itself.</summary>
public partial struct RecursionDepthWalker
{
    public int Step;

    [GpuDeviceFunction]
    public int Walk(int n) => n == 0 ? 0 : Step + Walk(n - 1);
}

/// <summary>
/// A struct whose property reads itself. Two kernels use it: the generated code of both holds the check of the property,
/// at the same place of the source.
/// </summary>
public partial struct RecursionPropertyWalker
{
    public int Left;

    public int Total
    {
        get
        {
            if (Left == 0)
            {
                return 0;
            }

            var next = new RecursionPropertyWalker { Left = Left - 1 };
            return 5 + next.Total;
        }
    }
}

/// <summary>128 KiB: as large as the margin of a stack check on both CPU paths.</summary>
[InlineArray(32 * 1024)]
public struct RecursionLargeValues
{
    public int Element;
}

/// <summary>A large struct whose values the kernels make without a local.</summary>
public partial struct RecursionLargeStruct
{
    public RecursionLargeValues Values;
    public int Seed;

    public static explicit operator int(RecursionLargeStruct value) =>
        value.Values[value.Seed % (32 * 1024)] + value.Seed;
}

/// <summary>A struct whose primary constructor calls itself in a field initializer.</summary>
public partial struct RecursionPrimaryConstructor(int n)
{
    public int Value = n == 0 ? 0 : 1 + new RecursionPrimaryConstructor(n - 1).Value;
}

/// <summary>
/// Recursive device functions for <see cref="RecursionStackTests"/>. Thread <c>tid</c> recurses <c>depths[tid]</c>
/// times, so one thread can run out of stack while the others of the launch finish.
/// </summary>
[SkipSnapshotConsistency]
public static partial class RecursionStackKernels
{
    [GpuDeviceFunction]
    public static int Deep(int n) => n == 0 ? 0 : 1 + Deep(n - 1);

    [GpuDeviceFunction]
    public static int Even(int n) => n == 0 ? 1 : Odd(n - 1);

    [GpuDeviceFunction]
    public static int Odd(int n) => n == 0 ? 0 : Even(n - 1);

    [GpuDeviceFunction]
    public static int Guarded(int n, int[] counts, int slot)
    {
        using (var guard = new RecursionDisposeCounter { Counts = counts, Slot = slot })
        {
            return n == 0 ? 0 : 1 + Guarded(n - 1, counts, slot);
        }
    }

    [GpuKernel]
    public static void DeepKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = Deep(depths[tid]);
    }

    [GpuKernel]
    public static void MutualKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = Even(depths[tid]);
    }

    [GpuKernel]
    public static void LocalFunctionKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int Down(int n) => n == 0 ? 0 : 2 + Down(n - 1);
        result[tid] = Down(depths[tid]);
    }

    [GpuKernel]
    public static void StructMemberKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        var walker = new RecursionDepthWalker { Step = 3 };
        result[tid] = walker.Walk(depths[tid]);
    }

    [GpuKernel]
    public static void PropertyKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        var walker = new RecursionPropertyWalker { Left = depths[tid] };
        result[tid] = walker.Total;
    }

    [GpuKernel]
    public static void PropertyPlusOneKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        var walker = new RecursionPropertyWalker { Left = depths[tid] };
        result[tid] = walker.Total + 1;
    }

    [GpuKernel]
    public static void GuardedKernel(int[] depths, int[] counts, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = Guarded(depths[tid], counts, tid);
    }

    // The recursion starts after a block barrier: the stack build (which runs one stack per thread) checks there too
    [GpuKernel]
    public static void AfterBarrierKernel(int[] depths, int[] result)
    {
        int tid = ThreadIndex.X;
        var shared = new SharedMemory<int>(1);
        if (tid == 0)
        {
            shared[0] = 1;
        }

        Gpu.SyncThreads();
        result[tid] = Deep(depths[tid]) + shared[0];
    }

    [GpuKernel]
    public static void PrimaryConstructorKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = new RecursionPrimaryConstructor(depths[tid]).Value;
    }

    // A recursive local function with a using, in a kernel that is not recursive itself and has no barrier
    [GpuKernel]
    public static void LocalFunctionUsingKernel(int[] depths, int[] counts, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;

        int Down(int n)
        {
            using (var guard = new RecursionDisposeCounter { Counts = counts, Slot = tid })
            {
                return n == 0 ? 0 : 1 + Down(n - 1);
            }
        }

        result[tid] = Down(depths[tid]);
    }

    // The same after a block barrier: the stack build runs a copy of the local function
    [GpuKernel]
    public static void LocalFunctionUsingAfterBarrierKernel(int[] depths, int[] counts, int[] result)
    {
        int tid = ThreadIndex.X;
        var shared = new SharedMemory<int>(1);
        if (tid == 0)
        {
            shared[0] = 1;
        }

        Gpu.SyncThreads();

        int Down(int n)
        {
            using (var guard = new RecursionDisposeCounter { Counts = counts, Slot = tid })
            {
                return n == 0 ? 0 : 1 + Down(n - 1);
            }
        }

        result[tid] = Down(depths[tid]) + shared[0];
    }

    // About 32 KiB of locals: half the 64 KiB that are half of the margin of a check
    private const int WideLength = 8_000;

    // Each level fills a stack array, recurses, then reads it, so the array stays in the frame across the call.
    // Wide(n, seed) is n + 1
    [GpuDeviceFunction]
    public static int Wide(int n, int seed)
    {
        int[] scratch = new int[WideLength];
        for (int k = 0; k < WideLength; k++)
        {
            scratch[k] = seed + k;
        }

        int below = n == 0 ? 0 : Wide(n - 1, seed);
        int slot = n % WideLength;
        return below + scratch[slot] - seed - slot + 1;
    }

    // About 1 KiB per level: moves the start of Wide down the stack by `pad` KiB
    [GpuDeviceFunction]
    public static int Padded(int pad, int n, int seed)
    {
        int[] filler = new int[256];
        filler[pad % 256] = pad;
        int value = pad == 0 ? Wide(n, seed) : Padded(pad - 1, n, seed);
        return value + filler[pad % 256] - pad;
    }

    [GpuKernel]
    public static void WideKernel(int[] pads, int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = Padded(pads[tid], depths[tid], tid);
    }

    // 128 KiB of stackalloc: as large as the margin of a stack check on both CPU paths
    private const int LargeLength = 32 * 1024;

    // LargeLeaf(n) is n
    [GpuDeviceFunction]
    public static int LargeLeaf(int n)
    {
        Span<int> scratch = stackalloc int[LargeLength];
        for (int k = 0; k < LargeLength; k++)
        {
            scratch[k] = n + k;
        }

        int slot = n % LargeLength;
        return scratch[slot] - slot;
    }

    // Three frames of 48 KiB below the recursive function, none of them larger than the margin alone.
    // ChainTop(n) is 3 * n
    private const int ChainLength = 12 * 1024;

    [GpuDeviceFunction]
    public static int ChainBottom(int n)
    {
        Span<int> scratch = stackalloc int[ChainLength];
        for (int k = 0; k < ChainLength; k++)
        {
            scratch[k] = n + k;
        }

        int slot = n % ChainLength;
        return scratch[slot] - slot;
    }

    [GpuDeviceFunction]
    public static int ChainMiddle(int n)
    {
        Span<int> scratch = stackalloc int[ChainLength];
        for (int k = 0; k < ChainLength; k++)
        {
            scratch[k] = n + k;
        }

        int below = ChainBottom(n);
        int slot = n % ChainLength;
        return below + scratch[slot] - slot;
    }

    [GpuDeviceFunction]
    public static int ChainTop(int n)
    {
        Span<int> scratch = stackalloc int[ChainLength];
        for (int k = 0; k < ChainLength; k++)
        {
            scratch[k] = n + k;
        }

        int below = ChainMiddle(n);
        int slot = n % ChainLength;
        return below + scratch[slot] - slot;
    }

    // Calls a function with a large frame at every level, whose own frame is small. Each of these is n + 1
    [GpuDeviceFunction]
    public static int OverLargeLeaf(int n) => n == 0 ? 1 : LargeLeaf(n) - n + 1 + OverLargeLeaf(n - 1);

    [GpuDeviceFunction]
    public static int OverChain(int n) => n == 0 ? 1 : ChainTop(n) - 3 * n + 1 + OverChain(n - 1);

    // The large frame is that of the recursive function
    [GpuDeviceFunction]
    public static int LargeOwnFrame(int n)
    {
        Span<int> scratch = stackalloc int[LargeLength];
        for (int k = 0; k < LargeLength; k++)
        {
            scratch[k] = n + k;
        }

        int below = n == 0 ? 0 : LargeOwnFrame(n - 1);
        int slot = n % LargeLength;
        return below + scratch[slot] - slot - n + 1;
    }

    // Two functions that call each other, where only one has a large frame
    [GpuDeviceFunction]
    public static int SmallOfPair(int n) => n == 0 ? 1 : 1 + LargeOfPair(n - 1);

    [GpuDeviceFunction]
    public static int LargeOfPair(int n)
    {
        Span<int> scratch = stackalloc int[LargeLength];
        for (int k = 0; k < LargeLength; k++)
        {
            scratch[k] = n + k;
        }

        int below = n == 0 ? 0 : SmallOfPair(n - 1);
        int slot = n % LargeLength;
        return below + scratch[slot] - slot - n + 1;
    }

    // Each of these is Seed: the values of a new struct are 0
    [GpuDeviceFunction]
    public static int ReadLargeIn(in RecursionLargeStruct value, int index) => value.Values[index] + value.Seed;

    [GpuDeviceFunction]
    public static int ReadLargeByValue(RecursionLargeStruct value, int index) => value.Values[index] + value.Seed;

    // The large frame is a struct value without a name: an argument of an in parameter, an argument passed by value
    // and the operand of a user-defined conversion
    [GpuDeviceFunction]
    public static int InTemporary(int n) => ReadLargeIn(new RecursionLargeStruct { Seed = n }, n % LargeLength);

    [GpuDeviceFunction]
    public static int ByValueTemporary(int n) =>
        ReadLargeByValue(new RecursionLargeStruct { Seed = n }, n % LargeLength);

    [GpuDeviceFunction]
    public static int OperatorTemporary(int n) => (int)new RecursionLargeStruct { Seed = n };

    [GpuDeviceFunction]
    public static int OverInTemporary(int n) => n == 0 ? 1 : InTemporary(n) - n + 1 + OverInTemporary(n - 1);

    [GpuDeviceFunction]
    public static int OverByValueTemporary(int n) =>
        n == 0 ? 1 : ByValueTemporary(n) - n + 1 + OverByValueTemporary(n - 1);

    [GpuDeviceFunction]
    public static int OverOperatorTemporary(int n) =>
        n == 0 ? 1 : OperatorTemporary(n) - n + 1 + OverOperatorTemporary(n - 1);

    // Two functions side by side: the check asks for the larger one, so a C++ compiler must not put both into the frame
    // of the recursion
    [GpuDeviceFunction]
    public static int FirstSibling(int n)
    {
        RecursionLargeStruct value = default;
        value.Values[n % LargeLength] = n;
        return value.Values[n % LargeLength] + value.Seed;
    }

    [GpuDeviceFunction]
    public static int SecondSibling(int n)
    {
        RecursionLargeStruct value = default;
        value.Values[n % LargeLength] = n + 1;
        return value.Values[n % LargeLength] + value.Seed;
    }

    [GpuDeviceFunction]
    public static int OverSiblings(int n) =>
        n == 0 ? 1 : SecondSibling(n) - FirstSibling(n) + OverSiblings(n - 1);

    [GpuKernel]
    public static void OverSiblingsKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = OverSiblings(depths[tid]);
    }

    [GpuKernel]
    public static void OverInTemporaryKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = OverInTemporary(depths[tid]);
    }

    [GpuKernel]
    public static void OverByValueTemporaryKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = OverByValueTemporary(depths[tid]);
    }

    [GpuKernel]
    public static void OverOperatorTemporaryKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = OverOperatorTemporary(depths[tid]);
    }

    [GpuKernel]
    public static void OverLargeLeafKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = OverLargeLeaf(depths[tid]);
    }

    [GpuKernel]
    public static void OverChainKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = OverChain(depths[tid]);
    }

    [GpuKernel]
    public static void LargeOwnFrameKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = LargeOwnFrame(depths[tid]);
    }

    [GpuKernel]
    public static void LargePairKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = SmallOfPair(depths[tid]);
    }

    [GpuKernel]
    public static void LocalFunctionOverLargeLeafKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int Down(int n) => n == 0 ? 1 : LargeLeaf(n) - n + 1 + Down(n - 1);
        result[tid] = Down(depths[tid]);
    }

    // Two local functions that no call reaches, each with 700 KiB: together more than the stack of a thread has
    private const int UnusedLength = 180_000;

    [GpuKernel]
    public static void LocalFunctionBesideUnusedKernel(int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int Down(int n) => n == 0 ? 1 : 1 + Down(n - 1);

// The local functions are here for the frames that must not count
#pragma warning disable CS8321
        int FirstUnused(int n)
        {
            System.Span<int> scratch = stackalloc int[UnusedLength];
            scratch[n % UnusedLength] = n;
            return scratch[n % UnusedLength];
        }

        int SecondUnused(int n)
        {
            System.Span<int> scratch = stackalloc int[UnusedLength];
            scratch[n % UnusedLength] = n + 1;
            return scratch[n % UnusedLength];
        }
#pragma warning restore CS8321

        result[tid] = Down(depths[tid]);
    }

    // About 60 KiB of locals: just under the 64 KiB that are half of the margin of a check
    private const int NearLimitLength = 15_000;

    // Wide with a frame near the documented limit. NearLimit(n, seed) is n + 1
    [GpuDeviceFunction]
    public static int NearLimit(int n, int seed)
    {
        int[] scratch = new int[NearLimitLength];
        for (int k = 0; k < NearLimitLength; k++)
        {
            scratch[k] = seed + k;
        }

        int below = n == 0 ? 0 : NearLimit(n - 1, seed);
        int slot = n % NearLimitLength;
        return below + scratch[slot] - seed - slot + 1;
    }

    // About 1 KiB per level: moves the start of NearLimit down the stack by `pad` KiB
    [GpuDeviceFunction]
    public static int PaddedNearLimit(int pad, int n, int seed)
    {
        int[] filler = new int[256];
        filler[pad % 256] = pad;
        int value = pad == 0 ? NearLimit(n, seed) : PaddedNearLimit(pad - 1, n, seed);
        return value + filler[pad % 256] - pad;
    }

    [GpuKernel]
    public static void NearLimitKernel(int[] pads, int[] depths, int[] result)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        result[tid] = PaddedNearLimit(pads[tid], depths[tid], tid);
    }
}
