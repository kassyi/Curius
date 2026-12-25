using System;
using Kassyi.Curius.Core;

// A library: functions that take a reference to a part of a variable, one to read it and one to change it
namespace XasmLib
{
    public static partial class LibParts
    {
        [GpuDeviceFunction]
        public static void AddFirst(in Span<int> from, ref int total) => total += from[0];

        [GpuDeviceFunction]
        public static void Advance(ref Span<int> span) => span = span.Slice(1);

        [GpuDeviceFunction]
        public static void Increment(ref int value) => value++;
    }
}
