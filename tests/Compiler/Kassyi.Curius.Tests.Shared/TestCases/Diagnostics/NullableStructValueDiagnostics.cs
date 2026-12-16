#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Diagnostics;

public struct NullableNameHolder
{
    public string Name;
}

public static partial class NullableStructValueKernels
{
    [GpuKernel]
    public static void NullableReferenceFieldKernel(NullableNameHolder? holder, int[] output)
    {
        output[0] = holder.HasValue ? 1 : 0;
    }
}
