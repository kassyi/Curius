#nullable enable
using System;
using Kassyi.Curius.Core;

namespace StructMemberNeedParentheses
{
    public struct Point
    {
        public int C;
    }

    // A comparison and a parenthesized member access that read as a generic call when the parentheses are removed
    public static partial class ParenthesesKernels
    {
        [GpuDeviceFunction]
        public static int Pick(bool x, bool y) => (x ? 1 : 0) + (y ? 2 : 0);

        [GpuKernel]
        [SkipSnapshotConsistency("Analyzer-only case")]
        public static void Run(int[] data)
        {
            int a = 1, d = 2, e = 3;
            var b = new Point { C = 5 };
            data[0] = Pick(a < (b).C, d > (e));
        }
    }
}
