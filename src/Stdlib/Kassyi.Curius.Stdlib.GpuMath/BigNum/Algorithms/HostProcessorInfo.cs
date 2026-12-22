namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>One logical processor of a <see cref="HostTopology"/>.</summary>
/// <param name="Processor">The number of the logical processor, as <see cref="HostThreadAffinity"/> takes it.</param>
/// <param name="Core">The identifier of its physical core: logical processors with one value are SMT siblings.</param>
/// <param name="CacheDomain">The identifier of the L3 cache it shares with other cores.</param>
internal readonly record struct HostProcessorInfo(int Processor, int Core, int CacheDomain);
