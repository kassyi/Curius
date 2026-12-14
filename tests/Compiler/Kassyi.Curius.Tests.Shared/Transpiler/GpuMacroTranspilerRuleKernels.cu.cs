using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Transpiler;

[SkipSnapshotConsistency]
public partial class GpuMacroTranspilerRule_SadPath
{
    [GpuKernel]
    public static void Kernel()
    {
        var ptx = "nop;";
        // This will trigger CuriusDiagnostics.InlinePtxArgumentMustBeStringLiteral inside GpuMacroTranspilerRule
        Gpu.InlinePtx(ptx); 

        // This will trigger TranspileConstant path inside GpuMacroTranspilerRule
        var c = Gpu.Constant("MyConst");
    }
}
