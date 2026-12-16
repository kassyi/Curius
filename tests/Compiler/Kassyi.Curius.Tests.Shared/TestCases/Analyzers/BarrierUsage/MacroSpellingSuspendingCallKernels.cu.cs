using System;
using Kassyi.Curius.Core;
using static Kassyi.Curius.Core.Gpu;
using G = Kassyi.Curius.Core.Gpu;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.BarrierUsage;

// A suspending call in the body of Gpu.ForUnroll is inlined, however Gpu.ForUnroll is spelled (no CURI0062)
public static partial class MacroSpellingSuspendingCallKernels
{
    [GpuDeviceFunction]
    public static int Broadcast(int value) => Warp.ShuffleSync(0xFFFFFFFFu, value, 0);

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SpelledForUnrollKernel(int[] buffer)
    {
        Kassyi.Curius.Core.Gpu.ForUnroll(0, 2, i => { buffer[ThreadIndex.X] = Broadcast(buffer[ThreadIndex.X] + i); });
        G.ForUnroll(0, 2, i => { buffer[ThreadIndex.X] = Broadcast(buffer[ThreadIndex.X] + i); });
        ForUnroll(0, 2, i => { buffer[ThreadIndex.X] = Broadcast(buffer[ThreadIndex.X] + i); });
    }
}

// A user's own Gpu.ForUnroll is an ordinary method taking a lambda: a suspending call in it is CURI0062
public static partial class LookalikeMacroSuspendingCallKernels
{
    public static class Gpu
    {
        public static void ForUnroll(int start, int count, Action<int> body)
        {
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void LookalikeForUnrollKernel(int[] buffer)
    {
        Gpu.ForUnroll(0, 2, i => { buffer[ThreadIndex.X] = MacroSpellingSuspendingCallKernels.Broadcast(i); });
    }
}
