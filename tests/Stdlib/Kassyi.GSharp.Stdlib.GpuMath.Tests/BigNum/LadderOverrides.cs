#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>Sets the overrides of the ladder for one test and puts them back afterwards.</summary>
internal sealed class LadderOverrides : IDisposable
{
    private readonly int? _minWords = CooperativeMegaKernelLauncher.InverseSqrtLadderMinWordsOverride;
    private readonly int? _singleBlockLength =
        CooperativeMegaKernelLauncher.InverseSqrtLadderSingleBlockMaxLengthOverride;
    private readonly int? _hostMaxLength = CooperativeMegaKernelLauncher.InverseSqrtLadderHostMaxLengthOverride;
    private readonly bool? _check = CooperativeMegaKernelLauncher.InverseSqrtLadderCheckOverride;
    private readonly GpuBigUInt? _trace = CooperativeMegaKernelLauncher.InverseSqrtLadderTraceOverride;

    public LadderOverrides(int? minWords, int? singleBlockLength = null, bool? check = true,
        GpuBigUInt? trace = null, int? hostMaxLength = null)
    {
        CooperativeMegaKernelLauncher.InverseSqrtLadderMinWordsOverride = minWords;
        CooperativeMegaKernelLauncher.InverseSqrtLadderHostMaxLengthOverride = hostMaxLength;
        CooperativeMegaKernelLauncher.InverseSqrtLadderSingleBlockMaxLengthOverride = singleBlockLength;
        CooperativeMegaKernelLauncher.InverseSqrtLadderCheckOverride = check;
        CooperativeMegaKernelLauncher.InverseSqrtLadderTraceOverride = trace;
    }

    public void Dispose()
    {
        CooperativeMegaKernelLauncher.InverseSqrtLadderMinWordsOverride = _minWords;
        CooperativeMegaKernelLauncher.InverseSqrtLadderHostMaxLengthOverride = _hostMaxLength;
        CooperativeMegaKernelLauncher.InverseSqrtLadderSingleBlockMaxLengthOverride = _singleBlockLength;
        CooperativeMegaKernelLauncher.InverseSqrtLadderCheckOverride = _check;
        CooperativeMegaKernelLauncher.InverseSqrtLadderTraceOverride = _trace;
    }
}
