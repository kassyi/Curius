// ReSharper disable All
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

public class CopiedToEvaluatedLocalAccepted
{
    public void CopyAndEvaluate(GpuBigInt a, GpuBigInt b, GpuBigUInt dest)
    {
        GpuBigIntExpr first = a + b;
        GpuBigIntExpr second = first;
        second.Evaluate(dest);
    }
}
