#nullable enable
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>Sets the overrides of the ladder for one test and puts them back afterwards.</summary>
internal sealed class LadderOverrides : IDisposable
{
    private readonly int? _minWords = InverseSqrtLadderLauncher.MinWordsOverride;
    private readonly int? _singleBlockLength =
        InverseSqrtLadderLauncher.SingleBlockMaxLengthOverride;
    private readonly int? _hostMaxLength = InverseSqrtLadderLauncher.HostMaxLengthOverride;
    private readonly bool? _check = InverseSqrtLadderLauncher.CheckOverride;
    private readonly GpuBigUInt? _trace = InverseSqrtLadderLauncher.TraceOverride;

    public LadderOverrides(int? minWords, int? singleBlockLength = null, bool? check = true,
        GpuBigUInt? trace = null, int? hostMaxLength = null)
    {
        InverseSqrtLadderLauncher.MinWordsOverride = minWords;
        InverseSqrtLadderLauncher.HostMaxLengthOverride = hostMaxLength;
        InverseSqrtLadderLauncher.SingleBlockMaxLengthOverride = singleBlockLength;
        InverseSqrtLadderLauncher.CheckOverride = check;
        InverseSqrtLadderLauncher.TraceOverride = trace;
    }

    public void Dispose()
    {
        InverseSqrtLadderLauncher.MinWordsOverride = _minWords;
        InverseSqrtLadderLauncher.HostMaxLengthOverride = _hostMaxLength;
        InverseSqrtLadderLauncher.SingleBlockMaxLengthOverride = _singleBlockLength;
        InverseSqrtLadderLauncher.CheckOverride = _check;
        InverseSqrtLadderLauncher.TraceOverride = _trace;
    }
}
