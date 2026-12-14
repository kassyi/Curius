using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public class GEN_36_MacroArgumentSadPath
{
    [GpuKernel]
    public static void MyKernel()
    {
        int count = 10;
        int sum = 0;
        
        // Error CURI0012: arg must be constant
        Gpu.ForUnroll(0, count, i => 
        {
            sum += i;
        });
        
        string ptxStr = "mov.u32 %0, %1;";
        // Error CURI0006: arg must be string literal
        Gpu.InlinePtx(ptxStr);

        // Error CURI0003: arg must be lambda expression
        // Intentionally passing null! to assert analyzer diagnostic when macro argument is not a lambda.
        Gpu.SyncGrid(null!);
    }
}
