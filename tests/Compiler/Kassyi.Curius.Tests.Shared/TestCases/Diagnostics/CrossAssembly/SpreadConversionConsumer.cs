using System.Collections;
using Kassyi.Curius.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public static partial class ConsumerKernels
    {
        [GpuKernel]
        public static void SpreadConvertKernel(double[] data, int[] intData)
        {
            MetersBag spread = [..intData];
            MetersBag element = [intData[0]];
            data[0] = spread.Sum + element.Sum;
        }
    }

    // The items of an int array reach Add through the implicit operator Meters(int) of the library
    public partial struct MetersBag : IEnumerable
    {
        public double Sum;

        [GpuDeviceFunction]
        public void Add(Meters meters)
        {
            Sum += meters.V;
        }

        public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
    }
}
