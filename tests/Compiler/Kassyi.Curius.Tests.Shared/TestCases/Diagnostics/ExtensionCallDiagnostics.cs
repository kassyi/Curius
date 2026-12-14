using Kassyi.Curius.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics.ExtensionCalls
{
    public static partial class DeviceExtensions
    {
        [GpuDeviceFunction]
        public static int Plus(this int x, int y) => x + y;

        [GpuDeviceFunction]
        public static int AfterBarrier(this int x)
        {
            Gpu.SyncThreads();
            return x;
        }
    }

    // CURI0003 for an extension call of a device function that suspends
    public static partial class ExtensionCallKernels
    {
        [GpuKernel]
        public static void SuspendingExtensionKernel(int[] data)
        {
            data[ThreadIndex.X] = data[ThreadIndex.X].AfterBarrier();
        }

        [GpuKernel]
        public static void InterferingReceiverKernel(int[] data)
        {
            int value = data[ThreadIndex.X];
            data[ThreadIndex.X] = value.Plus(value++);
        }

        [GpuKernel]
        public static void IndependentReceiverKernel(int[] data, int step)
        {
            int value = data[ThreadIndex.X];
            data[ThreadIndex.X] = value.Plus(step) +
                StackLinqExtensions.Take(count: step, source: StackLinqExtensions.Skip(data.AsStackEnumerable(), 1)).Sum();
        }
    }
}
