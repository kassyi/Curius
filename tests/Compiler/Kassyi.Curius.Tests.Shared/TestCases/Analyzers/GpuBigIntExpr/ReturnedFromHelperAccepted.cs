// ReSharper disable All
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

public class ReturnedFromHelperAccepted
{
    public GpuBigIntExpr BuildExpression(GpuBigInt a, GpuBigInt b)
    {
        GpuBigIntExpr e = a + b;
        return e;
    }
}
