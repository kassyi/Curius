namespace Kassyi.Curius.Compiler.Targets;

/// <summary>
/// The launch limits of the GPUs the project's fatbin may run on (<c>CuriusTargetArchitectures</c>): the strictest
/// value over every compute capability of <see cref="Architectures"/>, so that a launch passes only when every one
/// of those GPUs accepts it.
/// </summary>
/// <remarks>
/// <see cref="GpuArchitectureLimits.Resolve"/> makes the value; it compares by value, so the generator steps that
/// depend on it rerun only when the setting changes. When no compute capability of the setting is in the table of
/// <see cref="GpuArchitectureLimits"/>, <see cref="IsKnown"/> is <see langword="false"/> and every limit is 0.
/// </remarks>
/// <param name="Architectures">The compute capabilities of the table the fatbin may run on, oldest first.</param>
/// <param name="MaxSharedMemoryPerBlockOptIn">The smallest shared memory per block with opt-in, in bytes.</param>
/// <param name="UnknownArchitectures">
/// The architectures of the setting (as written, <c>sm_72</c>, <c>compute_130</c>) whose compute capability the table
/// does not have; their limits are left out.
/// </param>
/// <param name="MaxSharedMemoryPerBlockAllowingOversized">
/// The smallest shared memory per block, in bytes, when kernels allowing oversized shared memory use their oversized
/// configuration.
/// </param>
/// <param name="HasPtx">
/// Whether the fatbin carries PTX (<c>compute_</c> code) that the driver can compile for GPUs newer than the table
/// knows; architecture-specific PTX (<c>compute_90a</c>) runs on its own compute capability only and does not count.
/// </param>
internal readonly record struct TargetLimits(
    EquatableArray<GpuArchitecture> Architectures,
    int MaxSharedMemoryPerBlockOptIn,
    EquatableArray<string> UnknownArchitectures,
    int MaxSharedMemoryPerBlockAllowingOversized,
    bool HasPtx = false)
{
    /// <summary>Whether at least one compute capability the fatbin may run on is in the table.</summary>
    public bool IsKnown => !Architectures.IsDefaultOrEmpty;

    /// <summary>
    /// The largest shared memory per block with opt-in over the compute capabilities of <see cref="Architectures"/>, in
    /// bytes; 0 when <see cref="IsKnown"/> is <see langword="false"/>. A launch above it fails on every one of them.
    /// </summary>
    public int MaxSharedMemoryPerBlockOptInAnyTarget => !IsKnown
        ? 0
        : Architectures
            .AsStackEnumerable()
            .Select(static row => row.MaxSharedMemoryPerBlockOptIn)
            .Max();

    /// <summary>
    /// The largest shared memory per block over the compute capabilities of <see cref="Architectures"/> when a kernel
    /// allowing oversized shared memory uses its oversized configuration, in bytes; 0 when <see cref="IsKnown"/> is
    /// <see langword="false"/>.
    /// </summary>
    public int MaxSharedMemoryPerBlockAllowingOversizedAnyTarget => !IsKnown
        ? 0
        : Architectures
            .AsStackEnumerable()
            .Select(static row => row.MaxOversizedSharedMemoryPerBlock > row.MaxSharedMemoryPerBlockOptIn
                ? row.MaxOversizedSharedMemoryPerBlock
                : row.MaxSharedMemoryPerBlockOptIn)
            .Max();

    /// <summary>
    /// The SASS name (<c>sm_86</c>) of the oldest compute capability whose opt-in limit is
    /// <see cref="MaxSharedMemoryPerBlockOptIn"/>, to name the GPU that rejects a launch; empty when
    /// <see cref="IsKnown"/> is <see langword="false"/>.
    /// </summary>
    public string SharedMemoryLimitArchitecture => Architectures
        .AsStackEnumerable()
        .TryFirst(
            MaxSharedMemoryPerBlockOptIn,
            static (row, limit) => row.MaxSharedMemoryPerBlockOptIn == limit,
            out var strictest
        )
        ? strictest.Name
        : "";

    /// <summary>
    /// The SASS name (<c>sm_86</c>) of the oldest compute capability whose limit allowing oversized shared memory is
    /// <see cref="MaxSharedMemoryPerBlockAllowingOversized"/>, to name the GPU that rejects a launch; empty when
    /// <see cref="IsKnown"/> is <see langword="false"/>.
    /// </summary>
    public string OversizedSharedMemoryLimitArchitecture => Architectures
        .AsStackEnumerable()
        .TryFirst(
            MaxSharedMemoryPerBlockAllowingOversized,
            static (row, limit) =>
                (row.MaxOversizedSharedMemoryPerBlock > row.MaxSharedMemoryPerBlockOptIn
                    ? row.MaxOversizedSharedMemoryPerBlock
                    : row.MaxSharedMemoryPerBlockOptIn) == limit,
            out var strictest
        )
        ? strictest.Name
        : "";

    /// <summary>
    /// Whether at least one compute capability is known, no unknown architecture is present, and no target GPU has an
    /// oversized shared memory configuration (for diagnostic CURI0116).
    /// </summary>
    public bool HasNoOversizedTarget =>
        IsKnown &&
        UnknownArchitectures.IsDefaultOrEmpty &&
        !Architectures.AsStackEnumerable().Any(
            static row => row.MaxOversizedSharedMemoryPerBlock > row.MaxSharedMemoryPerBlockOptIn);

    /// <summary>
    /// The compute capabilities whose largest GPU limits the grid of a cooperative kernel, oldest first: each of
    /// <see cref="Architectures"/> with a confirmed number of multiprocessors that no other one covers
    /// (<see cref="CooperativeCapacity.Covers"/>). The launch passes only when it fits on every one of them.
    /// </summary>
    public ImmutableArray<GpuArchitecture> PlanCooperativeChecks()
    {
        var checks = ImmutableArray.CreateBuilder<GpuArchitecture>();
        if (!IsKnown)
        {
            return checks.ToImmutable();
        }

        foreach (var row in Architectures)
        {
            if (row.Cooperative.MaxMultiprocessors == 0)
            {
                continue;
            }

            var covered = false;
            foreach (var other in Architectures)
            {
                // Of two equal rows, the older one is the check
                covered |= other != row && other.Cooperative.MaxMultiprocessors > 0 &&
                           other.Cooperative.Covers(row.Cooperative) &&
                           (!row.Cooperative.Covers(other.Cooperative) || !other.IsAtLeast(row.Major, row.Minor));
            }

            if (!covered)
            {
                checks.Add(row);
            }
        }

        return checks.ToImmutable();
    }

    /// <summary>
    /// Plans the target GPU shared memory check for a kernel, returning the maximum bytes, the architecture name, and
    /// any oversized shared memory hint for unmarked kernels.
    /// </summary>
    public TargetSharedMemoryPlan? PlanSharedMemoryCheck(bool allowsOversized)
    {
        if (!IsKnown)
        {
            return null;
        }

        if (allowsOversized)
        {
            return new TargetSharedMemoryPlan(
                MaxSharedMemoryPerBlockAllowingOversized,
                OversizedSharedMemoryLimitArchitecture,
                HintMaxBytes: 0);
        }

        var hint = MaxSharedMemoryPerBlockAllowingOversized > MaxSharedMemoryPerBlockOptIn
            ? MaxSharedMemoryPerBlockAllowingOversized
            : 0;

        return new TargetSharedMemoryPlan(
            MaxSharedMemoryPerBlockOptIn,
            SharedMemoryLimitArchitecture,
            HintMaxBytes: hint);
    }
}
