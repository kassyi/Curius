using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>
/// An exported device function that keeps a span across a barrier. No state machine can keep it, so its record has only
/// a stack form for the CPU paths.
/// </summary>
public static partial class LibStackOnly
{
    /// <summary>Writes an element of the thread through a span, and reads it back after the barrier.</summary>
    [GpuDeviceFunction]
    public static int ReadBackAfterBarrier(int[] data, int index)
    {
        Span<int> own = data.AsSpan(index, 1);
        own[0] = index + 5;
        Gpu.SyncThreads();
        return own[0] * 10;
    }
}
