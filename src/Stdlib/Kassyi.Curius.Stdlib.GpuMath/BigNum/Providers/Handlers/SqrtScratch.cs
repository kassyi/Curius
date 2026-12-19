namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The device numbers that an inverse square root mega-kernel uses as scratch, in the roles of
/// <see cref="GpuBigIntSqrtKernels.AotContexts.IterationScratch"/> and of its carry word.
/// </summary>
internal readonly record struct SqrtScratch(
    GpuBigUInt XSquared,
    GpuBigUInt AxSquared,
    GpuBigUInt Diff,
    GpuBigUInt NextXUnshifted,
    GpuBigUInt NextXShifted,
    GpuBigUInt CarryBuffer)
{
    /// <summary>The scratch numbers as the kernel's argument; the carry word is a separate one.</summary>
    public GpuBigIntSqrtKernels.AotContexts.IterationScratch ToIterationScratch() => new()
    {
        XSquared = XSquared.ToProxy(),
        AxSquared = AxSquared.ToProxy(),
        Diff = Diff.ToProxy(),
        NextXUnshifted = NextXUnshifted.ToProxy(),
        NextXShifted = NextXShifted.ToProxy()
    };
}
