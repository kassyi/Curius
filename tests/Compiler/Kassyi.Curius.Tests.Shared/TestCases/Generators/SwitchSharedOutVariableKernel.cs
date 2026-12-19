using Kassyi.Curius.Core;

namespace SwitchSharedOutVariable;

// Both sections use the out variable of the first one, so the generated code declares it before the switch, with the
// type of a parameter that another file declares
public static partial class Kernels
{
    [GpuKernel]
    public static void SharedOutVariableKernel(int[] output, int mode)
    {
        switch (mode)
        {
            case 0:
                Reader.Read(out var value);
                output[0] = (int)(value >> 4);
                break;
            default:
                value = 7;
                output[0] = (int)value;
                break;
        }
    }
}
