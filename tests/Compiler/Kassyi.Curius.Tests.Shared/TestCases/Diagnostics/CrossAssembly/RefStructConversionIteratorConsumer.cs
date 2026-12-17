using System.Collections.Generic;
using Kassyi.Curius.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public static partial class ConsumerKernels
    {
        // A standalone iterator is transpiled once on its own to report what it cannot emit; it checks the records of
        // the library for the consumer's dialect, as its consumer does
        [GpuDeviceFunction]
        public static IEnumerable<int> Converted(int start, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Scaled s = start + i;
                yield return (int)s;
            }
        }

        [GpuKernel]
        public static void ConvertKernel(int[] data)
        {
            foreach (var x in Converted(data[0], 2))
            {
                data[1] += x;
            }
        }
    }
}
