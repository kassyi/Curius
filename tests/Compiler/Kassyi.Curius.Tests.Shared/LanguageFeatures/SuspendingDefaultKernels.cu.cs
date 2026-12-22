#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.LanguageFeatures
{
    // Optional parameters that a call omits, in device functions that reach a barrier: the call is then written for the
    // function that suspends, and the omitted argument is written from the default value of the parameter
    [SkipSnapshotConsistency("SuspendingDefaultTests checks the values that the kernels write")]
    public static partial class SuspendingDefaultKernels
    {
        [GpuDeviceFunction]
        public static int StringDefaultValues(int t, string s = "abc", string? z = null)
        {
            Gpu.SyncThreads();
            return t + (s.Length * 10) + (z is null ? 1000 : z.Length);
        }

        [GpuKernel]
        public static void StringDefaultKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = StringDefaultValues(t) + StringDefaultValues(t, "hello", "xy");
        }

        [GpuDeviceFunction]
        public static int NullableEnumDefaultValues(int t, DayOfWeek? day = DayOfWeek.Monday, DayOfWeek? none = null)
        {
            Gpu.SyncThreads();
            return t + (day.HasValue ? (int)day.Value * 10 : -1) + (none.HasValue ? 100 : 0);
        }

        [GpuKernel]
        public static void NullableEnumDefaultKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int omitted = NullableEnumDefaultValues(t);
            int written = NullableEnumDefaultValues(t, DayOfWeek.Friday, DayOfWeek.Sunday);
            o[t] = omitted + written;
        }
    }
}
