using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers;

public class CURI_32_33_UnrollStaticDeterminism
{
    [GpuKernel]
    public static unsafe void SadPath_CURI0032_DynamicBounds(int* data, int dynamicLength, [GpuReadOnly] int gpuConstLength)
    {
        // Error CURI0032: Normal dynamic parameter
        Gpu.Hint.Unroll();
        for (int i = 0; i < dynamicLength; i++)
        {
            data[i] = 1;
        }

        // Error CURI0032: [GpuReadOnly] is an execution-time constant, not compile-time
        Gpu.Hint.Unroll();
        for (int j = 0; j < gpuConstLength; j++)
        {
            data[j] = 2;
        }

        int localDynamic = data[0];
        // Error CURI0032: Local variable assigned dynamically
        Gpu.Hint.Unroll();
        for (int k = 0; k < localDynamic; k++)
        {
            data[k] = 3;
        }
    }

    [GpuKernel]
    public static unsafe void SadPath_CURI0033_DynamicControlFlow(int* data)
    {
        // Warning CURI0033: While loop with break
        int i = 0;
        Gpu.Hint.Unroll();
        while (i < 10)
        {
            if (data[i] == 0)
            {
                break;
            }

            i++;
        }

        // Warning CURI0033: For loop with return
        Gpu.Hint.Unroll();
        for (int j = 0; j < 10; j++)
        {
            if (data[j] == 1)
            {
                return;
            }
        }
    }
}
