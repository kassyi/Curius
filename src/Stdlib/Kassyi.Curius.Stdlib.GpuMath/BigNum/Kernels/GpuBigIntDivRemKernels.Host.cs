namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

public static partial class GpuBigIntDivRemKernels
{
    /// <summary>
    /// Warms up the module error sites and resolves the <c>CUfunction</c> handle for
    /// <see cref="ReciprocalNewtonRaphsonMegaKernel"/> in the active CUDA context.
    /// </summary>
    internal static IntPtr ResolveReciprocalNewtonRaphsonMegaKernel()
    {
        WarmupFunctionPointerReciprocalNewtonRaphsonMegaKernel();
        return __curius_host.__curius_functions.__curius_hfunc_ReciprocalNewtonRaphsonMegaKernel.Resolve();
    }

    /// <summary>
    /// Warms up the module error sites and resolves the <c>CUfunction</c> handle for
    /// <see cref="ModPowNttMegaKernel"/> in the active CUDA context.
    /// </summary>
    internal static IntPtr ResolveModPowNttMegaKernel()
    {
        WarmupFunctionPointerModPowNttMegaKernel();
        return __curius_host.__curius_functions.__curius_hfunc_ModPowNttMegaKernel.Resolve();
    }
}
