// ReSharper disable All
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

public class CompileToGraphExampleAccepted
{
    public void CompileExample(GpuWorkspace ws, GpuBigInt a, GpuBigInt b)
    {
        GpuBigIntExpr e = (GpuBigIntExpr)a + b;
        using var g = e.CompileToGraph(ws);
    }
}
