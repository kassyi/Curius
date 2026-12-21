using Kassyi.Curius.Core;
using XasmLib;

namespace CrossAssemblyConsumer
{
    public static partial class LeaseStatementKernels
    {
        [GpuKernel]
        public static void CallKernel(int[] data)
        {
            using (var lease = new Lease())
            {
                data[0] = lease.V;
            }
        }
    }
}
