#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

[InlineArray(3)]
public struct RaceCells
{
    private int _element;
}

/// <summary>An element with an inline array, which a loop reads or writes.</summary>
public struct RaceCellBlock
{
    public int Tag;
    public RaceCells Cells;
}

/// <summary>
/// Loops over an inline array that the race detector of the managed path judges. <see cref="RefForeachRaceTests"/>
/// names the line and the column of each access, so a change of the lines here changes the positions there.
/// </summary>
[SkipSnapshotConsistency("Run by RefForeachRaceTests, which checks what the race detector of the managed path reports")]
public static partial class RefForeachRaceKernels
{
    // Each thread writes the cells of its own element: no race
    [GpuKernel]
    public static void OwnElementKernel(RaceCellBlock[] a)
    {
        int t = ThreadIndex.X;
        foreach (ref int cell in a[t].Cells)
        {
            cell += t;
        }
    }

    // Every thread writes the same cells through the variable of the loop: a race of two writes
    [GpuKernel]
    public static void WriteKernel(RaceCellBlock[] a)
    {
        foreach (ref int cell in a[0].Cells)
        {
            cell = 1;
        }
    }

    // Thread 0 writes a cell that the other threads read through the variable of the loop: a race of a write and a read
    [GpuKernel]
    public static void ReadKernel(RaceCellBlock[] a, int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            a[0].Cells[1] = 5;
        }
        else
        {
            foreach (ref readonly int cell in a[0].Cells)
            {
                output[t] += cell;
            }
        }
    }

    // The loop takes the locations of the cells and reads none of them: no race with the write of thread 0
    [GpuKernel]
    public static void CountKernel(RaceCellBlock[] a, int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            a[0].Cells[1] = 5;
        }
        else
        {
            foreach (ref int cell in a[0].Cells)
            {
                output[t]++;
            }
        }
    }

    // Thread 0 writes a cell, the other threads run a loop in a device function that reads none: no race
    [GpuKernel]
    public static void CountInFunctionKernel(RaceCellBlock[] a, int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            a[0].Cells[1] = 5;
        }
        else
        {
            output[t] = Count(ref a[0]);
        }
    }

    // The loop reads no cell, and after it every thread writes the same one: a race of the two writes after the loop
    [GpuKernel]
    public static void WriteAfterCountKernel(RaceCellBlock[] a, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = Count(ref a[0]);
        a[0].Cells[1] = t;
    }

    // Thread 0 writes a cell of the inline array that the loop of the other threads reads by value: a race
    [GpuKernel]
    public static void ValueLoopReadKernel(RaceCellBlock[] a, int[] output)
    {
        int t = ThreadIndex.X;
        if (t == 0)
        {
            a[0].Cells[1] = 5;
        }
        else
        {
            foreach (int cell in a[0].Cells)
            {
                output[t] += cell;
            }
        }
    }

    [GpuDeviceFunction]
    private static int Count(ref RaceCellBlock block)
    {
        int count = 0;
        foreach (ref int cell in block.Cells)
        {
            count++;
        }

        return count;
    }
}
