using Kassyi.Curius.Core;

namespace SwitchSharedOutVariable;

public static partial class Reader
{
    [GpuDeviceFunction]
    public static void Read(out int value)
    {
        value = 3;
    }
}
