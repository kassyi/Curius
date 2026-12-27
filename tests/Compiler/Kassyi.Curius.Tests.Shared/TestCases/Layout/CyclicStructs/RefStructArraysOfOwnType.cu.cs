using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Layout.CyclicStructs;

// Valid C#: arrays of a struct's own type inside ref struct parameters that cross a barrier. An array is a reference, so
// the search for the parts of a parameter ends there
[SkipSnapshotConsistency("Analyzer test case: CyclicStructLayoutTests")]
public static partial class RefStructArraysOfOwnType
{
    public struct Node
    {
        public Node[] Next;
        public int X;
    }

    public struct Left
    {
        public Right[] Next;
        public int X;
    }

    public struct Right
    {
        public Left[] Next;
        public int X;
    }

    [InlineArray(3)]
    public struct Nodes
    {
        private Node _element;
    }

    public ref struct Cursor
    {
        public Node Own;
        public Left Mutual;
        public Nodes Inline;
        public Span<int> Data;
        public int Position;
    }

    [GpuDeviceFunction]
    public static int Read(Cursor c)
    {
        c.Position++;
        c.Own.X++;
        c.Mutual.X++;
        Gpu.SyncThreads();
        return c.Position + c.Own.X + c.Mutual.X + c.Inline[1].X;
    }

    [GpuKernel]
    public static void ArraysOfOwnTypeKernel(int[] output)
    {
        output[0] = Read(default);
    }
}
