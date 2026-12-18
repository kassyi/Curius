using Kassyi.Curius.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public static partial class ConsumerKernels
    {
        [GpuKernel]
        public static void ConvertKernel(int[] data)
        {
            var a = new Scaled { V = data[0] };
            var b = new Scaled { V = data[1] };
            Scaled c = default;
            c = a + b;
            data[2] = c.V;
            var d = new Scaled { V = data[3] };
            c = a + b + d;
            data[4] = c.V;
        }
    }
}
