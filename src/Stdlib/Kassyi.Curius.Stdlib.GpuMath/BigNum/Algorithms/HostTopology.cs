namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>The logical processors of the machine with their cores and L3 cache domains, as plain data.</summary>
/// <param name="Processors">The logical processors, in any order.</param>
internal sealed record HostTopology(IReadOnlyList<HostProcessorInfo> Processors)
{
    /// <summary>
    /// A machine of <paramref name="processorCount"/> logical processors that is all one cache domain, each processor a
    /// core of its own: what a layout assumes when the topology cannot be read.
    /// </summary>
    public static HostTopology SingleDomain(int processorCount)
    {
        var processors = new HostProcessorInfo[Math.Max(processorCount, 0)];
        for (var i = 0; i < processors.Length; i++)
        {
            processors[i] = new HostProcessorInfo(i, i, 0);
        }

        return new HostTopology(processors);
    }

    /// <summary>
    /// Keeps the processors whose bit is set in <paramref name="allowed"/> (processor <c>p</c> is bit <c>p</c>), and
    /// drops every processor from 64 up.
    /// </summary>
    public HostTopology Restrict(ulong allowed)
    {
        var kept = new List<HostProcessorInfo>(Processors.Count);
        foreach (var info in Processors)
        {
            if (info.Processor is >= 0 and < 64 && ((allowed >> info.Processor) & 1UL) != 0)
            {
                kept.Add(info);
            }
        }

        return new HostTopology(kept);
    }
}
