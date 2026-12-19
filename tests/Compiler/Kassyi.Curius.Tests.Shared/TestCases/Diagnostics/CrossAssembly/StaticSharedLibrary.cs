using Kassyi.Curius.Core;

namespace XasmLib
{
    public static class SharedLib
    {
        [GpuDeviceFunction]
        public static void Shared40K(float[] data)
        {
            var s = new SharedMemory<float>(10240);
            s[0] = data[0];
        }

        [GpuDeviceFunction]
        public static void Shared30KCore(float[] data)
        {
            var s = new SharedMemory<float>(7680);
            s[0] = data[0];
        }

        [GpuDeviceFunction]
        public static void ViaFirst(float[] data)
        {
            Shared30KCore(data);
        }

        [GpuDeviceFunction]
        public static void ViaSecond(float[] data)
        {
            Shared30KCore(data);
        }
    }
}
