// ReSharper disable All
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

public class UsingDeclarationAccepted
{
    public void BuildExpression(GpuBigInt a, GpuBigInt b)
    {
        using GpuBigIntExpr e = a + b;
    }
}
