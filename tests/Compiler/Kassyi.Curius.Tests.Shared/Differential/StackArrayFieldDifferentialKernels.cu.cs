using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A count beside a pointer into a stack array.</summary>
public unsafe struct PointerAndCount
{
    public int* Start;
    public int Count;
}

/// <summary>A struct that contains a <see cref="PointerAndCount"/>.</summary>
public struct PointerAndCountOuter
{
    public PointerAndCount Inner;
}

/// <summary>
/// Device functions that pass the count of a struct by reference while the struct also points into a stack array. The
/// pointer they return refers to the data of the caller, so it stays valid after the stack array ends.
/// </summary>
[SkipSnapshotConsistency("Verified by StackArrayFieldDifferentialTests on the managed, native and CUDA paths")]
public static unsafe partial class StackArrayFieldDifferentialKernels
{
    [GpuDeviceFunction]
    public static int* Advance(int* start, in int count) => start + count;

    [GpuDeviceFunction]
    public static int* AdvanceByPointer(int* start, int* count) => start + *count;

    [GpuDeviceFunction]
    public static int* InField(int* start, int index)
    {
        int[] a = [1, 2];
        fixed (int* p = a)
        {
            PointerAndCount c = new PointerAndCount { Start = p, Count = index };
            return Advance(start, in c.Count);
        }
    }

    [GpuDeviceFunction]
    public static int* AddressOfField(int* start, int index)
    {
        int[] a = [1, 2];
        fixed (int* p = a)
        {
            PointerAndCount c = new PointerAndCount { Start = p, Count = index };
            return AdvanceByPointer(start, &c.Count);
        }
    }

    [GpuDeviceFunction]
    public static int* RefLocalToField(int* start, int index)
    {
        int[] a = [1, 2];
        fixed (int* p = a)
        {
            PointerAndCount c = new PointerAndCount { Start = p, Count = index };
            ref int n = ref c.Count;
            return Advance(start, in n);
        }
    }

    [GpuDeviceFunction]
    public static int* FieldOfRefLocal(int* start, int index)
    {
        int[] a = [1, 2];
        fixed (int* p = a)
        {
            PointerAndCount c = new PointerAndCount { Start = p, Count = index };
            ref PointerAndCount r = ref c;
            return Advance(start, in r.Count);
        }
    }

    [GpuDeviceFunction]
    public static int* NestedField(int* start, int index)
    {
        int[] a = [1, 2];
        fixed (int* p = a)
        {
            PointerAndCountOuter c = default;
            c.Inner.Start = p;
            c.Inner.Count = index;
            return Advance(start, in c.Inner.Count);
        }
    }

    [GpuDeviceFunction]
    public static int* FieldOfParameter(int* start, int index)
    {
        int* kept = start;
        {
            int[] a = [1, 2];
            fixed (int* p = a)
            {
                Keep(new PointerAndCount { Start = p, Count = index });
            }
        }

        return kept;

        void Keep(PointerAndCount h) => kept = Advance(start, in h.Count);
    }

    [GpuKernel]
    public static void FieldByReferenceKernel(int[] data, int[] result)
    {
        int t = ThreadIndex.X;
        fixed (int* start = data)
        {
            result[t * 6] = *InField(start, t);
            result[t * 6 + 1] = *AddressOfField(start, t);
            result[t * 6 + 2] = *RefLocalToField(start, t);
            result[t * 6 + 3] = *FieldOfRefLocal(start, t);
            result[t * 6 + 4] = *NestedField(start, t);
            result[t * 6 + 5] = *FieldOfParameter(start, t);
        }
    }
}
