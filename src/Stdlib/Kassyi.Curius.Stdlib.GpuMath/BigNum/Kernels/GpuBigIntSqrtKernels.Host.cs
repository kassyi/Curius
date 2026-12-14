namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

public static partial class GpuBigIntSqrtKernels
{
    /// <summary>
    /// Warms up the module error sites and resolves the <c>CUfunction</c> handle for
    /// <see cref="InverseSqrtNewtonRaphsonMegaKernel"/> in the active CUDA context.
    /// </summary>
    internal static IntPtr ResolveInverseSqrtNewtonRaphsonMegaKernel()
    {
        WarmupFunctionPointerInverseSqrtNewtonRaphsonMegaKernel();
        return __curius_host.__curius_functions.__curius_hfunc_InverseSqrtNewtonRaphsonMegaKernel.Resolve();
    }

    /// <summary>
    /// Warms up the module error sites and resolves the <c>CUfunction</c> handle for
    /// <see cref="InverseSqrtLadderMegaKernel"/> in the active CUDA context.
    /// </summary>
    internal static IntPtr ResolveInverseSqrtLadderMegaKernel()
    {
        WarmupFunctionPointerInverseSqrtLadderMegaKernel();
        return __curius_host.__curius_functions.__curius_hfunc_InverseSqrtLadderMegaKernel.Resolve();
    }
}
