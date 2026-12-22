using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public struct NestedWrap<T> where T : struct
{
    public T Inner;
}

public struct NestedOuter<T> where T : struct
{
    public struct Deep<U> where U : struct
    {
        public int N;

        // The constructor belongs to two generic types: the parameter that grows is the one of the inner type
        public Deep(int n)
        {
            N = n;
            if (n > 0)
            {
                N += new NestedOuter<T>.Deep<NestedWrap<U>>(n - 1).N;
            }
        }
    }
}

public static partial class GenericNestedExpansionKernels
{
    [GpuKernel]
    public static void NestedPolyKernel(int[] d)
    {
        d[0] = new NestedOuter<int>.Deep<int>(d[1]).N;
    }
}
