#nullable enable
using Kassyi.Curius.Compiler.Targets;

namespace Kassyi.Curius.Tests.Shared.Targets;

/// <summary>
/// The launch limits of the GPUs a <c>CuriusTargetArchitectures</c> setting may run on: which compute capabilities each
/// code reaches, and the strictest value of each limit over them.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class GpuArchitectureLimitsTests
{
    private const int KiB = 1024;

    // Every row from 8.6 on: the default PTX compute_86 runs on all of them
    private static readonly string[] s_fromSm86 =
        ["8.6", "8.7", "8.9", "9.0", "10.0", "10.3", "10.7", "11.0", "12.0", "12.1"];

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("compute_86,sm_86;compute_86,compute_86")]
    // compute_86 PTX alone reaches the same GPUs, and sm_86 alone is SASS plus that PTX
    [InlineData("compute_86")]
    [InlineData("sm_86")]
    public void Resolve_DefaultArchitectures_TakesTheStrictestOfEveryGpuFrom86On(string? setting)
    {
        var limits = GpuArchitectureLimits.Resolve(setting);

        Assert.Equal(s_fromSm86, Versions(limits));
        Assert.True(limits.IsKnown);
        Assert.Equal(99 * KiB, limits.MaxSharedMemoryPerBlockOptIn);
        Assert.Equal("sm_86", limits.SharedMemoryLimitArchitecture);
        Assert.Empty(limits.UnknownArchitectures);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    // SASS runs on the newer minor versions of its major version, not on the Tegra 8.7
    [InlineData("compute_86,sm_86", new[] { "8.6", "8.9" }, 99 * KiB, "sm_86")]
    [InlineData("compute_80,sm_80", new[] { "8.0", "8.6", "8.9" }, 99 * KiB, "sm_86")]
    [InlineData("compute_90,sm_90", new[] { "9.0" }, 227 * KiB, "sm_90")]
    [InlineData("compute_75,sm_75", new[] { "7.5" }, 64 * KiB, "sm_75")]
    // sm_75 alone adds PTX that every newer GPU runs; 7.5 stays the strictest
    [InlineData(
        "sm_75",
        new[] { "7.5", "8.0", "8.6", "8.7", "8.9", "9.0", "10.0", "10.3", "10.7", "11.0", "12.0", "12.1" },
        64 * KiB,
        "sm_75"
    )]
    // The Tegra 8.7 SASS runs on 8.7 only
    [InlineData("compute_87,sm_87", new[] { "8.7" }, 163 * KiB, "sm_87")]
    // Architecture-specific code runs on its own compute capability only, family-specific code on its family
    [InlineData("sm_90a", new[] { "9.0" }, 227 * KiB, "sm_90")]
    [InlineData("sm_100a", new[] { "10.0" }, 227 * KiB, "sm_100")]
    [InlineData("compute_100a,sm_100a", new[] { "10.0" }, 227 * KiB, "sm_100")]
    [InlineData("sm_107a", new[] { "10.7" }, 227 * KiB, "sm_107")]
    [InlineData("sm_100f", new[] { "10.0", "10.3", "10.7" }, 227 * KiB, "sm_100")]
    [InlineData("compute_103f,compute_103f", new[] { "10.3", "10.7" }, 227 * KiB, "sm_103")]
    [InlineData("sm_120f", new[] { "12.0", "12.1" }, 99 * KiB, "sm_120")]
    // PTX runs on every newer compute capability
    [InlineData(
        "compute_90,compute_90",
        new[] { "9.0", "10.0", "10.3", "10.7", "11.0", "12.0", "12.1" },
        99 * KiB,
        "sm_120"
    )]
    // Several entries: the union of the GPUs, the strictest value of each limit
    [InlineData("compute_90,sm_90;compute_107a,sm_107a", new[] { "9.0", "10.7" }, 227 * KiB, "sm_90")]
    [InlineData("compute_80,sm_80;compute_90,sm_90", new[] { "8.0", "8.6", "8.9", "9.0" }, 99 * KiB, "sm_86")]
    public void Resolve_Architectures_ReachTheGpusThatRunThem(
        string setting,
        string[] versions,
        int optIn,
        string strictest)
    {
        var limits = GpuArchitectureLimits.Resolve(setting);

        Assert.Equal(versions, Versions(limits));
        Assert.Equal(optIn, limits.MaxSharedMemoryPerBlockOptIn);
        Assert.Equal(strictest, limits.SharedMemoryLimitArchitecture);
        Assert.Empty(limits.UnknownArchitectures);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    // A compute capability newer than the table reaches no GPU: only the limits every GPU shares are left
    [InlineData("compute_130,sm_130", new[] { "sm_130" }, new string[0])]
    [InlineData("sm_123456", new[] { "sm_123456", "compute_123456" }, new string[0])]
    // An older one still reaches the GPUs of the table that run it, and is named once
    [InlineData(
        "sm_72;compute_72,sm_72",
        new[] { "sm_72", "compute_72" },
        new[] { "7.5", "8.0", "8.6", "8.7", "8.9", "9.0", "10.0", "10.3", "10.7", "11.0", "12.0", "12.1" }
    )]
    [InlineData("compute_86,sm_86;compute_101,sm_101", new[] { "sm_101" }, new[] { "8.6", "8.9", "10.3", "10.7" })]
    public void Resolve_ComputeCapabilityNotInTheTable_IsNamedAndLeftOut(
        string setting,
        string[] unknown,
        string[] versions)
    {
        var limits = GpuArchitectureLimits.Resolve(setting);

        Assert.Equal(unknown, limits.UnknownArchitectures);
        Assert.Equal(versions, Versions(limits));
        Assert.Equal(versions.Length != 0, limits.IsKnown);
        if (!limits.IsKnown)
        {
            Assert.Equal(0, limits.MaxSharedMemoryPerBlockOptIn);
            Assert.Equal("", limits.SharedMemoryLimitArchitecture);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Resolve_MalformedEntry_IsSkipped()
    {
        // The build reports the malformed entry as CURI5004; the limits come from the valid ones
        var limits = GpuArchitectureLimits.Resolve("foo;compute_90,sm_90;sm_8");

        Assert.Equal(new[] { "9.0" }, Versions(limits));
        Assert.Empty(limits.UnknownArchitectures);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Resolve_SameSetting_ComparesEqual()
    {
        // The generator steps after the setting stay cached while it does not change
        Assert.Equal(GpuArchitectureLimits.Resolve("sm_75;sm_120f"), GpuArchitectureLimits.Resolve("sm_75;sm_120f"));
        Assert.NotEqual(GpuArchitectureLimits.Resolve("sm_75"), GpuArchitectureLimits.Resolve("compute_75,sm_75"));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    // compute capability and shared memory per block with opt-in (KB): the CUDA Programming Guide, "Compute
    // Capabilities" (Table 34, "Maximum amount of shared memory per thread block", columns read from the colspans)
    [InlineData(7, 5, 64)]
    [InlineData(8, 0, 163)]
    [InlineData(8, 6, 99)]
    [InlineData(8, 7, 163)]
    [InlineData(8, 9, 99)]
    [InlineData(9, 0, 227)]
    [InlineData(10, 0, 227)]
    [InlineData(10, 3, 227)]
    [InlineData(10, 7, 227)]
    [InlineData(11, 0, 227)]
    [InlineData(12, 0, 99)]
    [InlineData(12, 1, 99)]
    public void Table_ComputeCapability_MatchesThePublishedLimits(
        int major,
        int minor,
        int optInKiB)
    {
        var row = Assert.Single(GpuArchitectureLimits.Table, r => r.Major == major && r.Minor == minor);

        Assert.Equal(optInKiB * KiB, row.MaxSharedMemoryPerBlockOptIn);
        Assert.Equal(major == 8 && minor == 7, row.IsTegra);
    }

    // Blocks, warps, threads and shared memory per multiprocessor: the same table of the guide. Multiprocessors of the
    // full chip: the architecture whitepapers of NVIDIA; of the smallest product (0: not confirmed): its data sheet
    // mutant: any number of the cooperative columns of GpuArchitectureLimits.Table
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(7, 5, 72, 6, 16, 32, 1024, 64)]
    [InlineData(8, 0, 128, 0, 32, 64, 2048, 164)]
    [InlineData(8, 6, 84, 6, 16, 48, 1536, 100)]
    [InlineData(8, 7, 0, 0, 0, 0, 0, 0)]
    [InlineData(8, 9, 144, 0, 24, 48, 1536, 100)]
    [InlineData(9, 0, 144, 0, 32, 64, 2048, 228)]
    [InlineData(10, 0, 0, 0, 0, 0, 0, 0)]
    [InlineData(10, 3, 160, 0, 32, 64, 2048, 228)]
    [InlineData(10, 7, 0, 0, 0, 0, 0, 0)]
    [InlineData(11, 0, 0, 0, 0, 0, 0, 0)]
    [InlineData(12, 0, 192, 0, 24, 48, 1536, 100)]
    [InlineData(12, 1, 48, 40, 24, 48, 1536, 100)]
    public void Table_CooperativeCapacity_MatchesThePublishedNumbers(int major, int minor, int largest, int smallest,
        int blocks, int warps, int threads, int sharedKiB)
    {
        var row = Assert.Single(GpuArchitectureLimits.Table, r => r.Major == major && r.Minor == minor);

        Assert.Equal(new CooperativeCapacity(largest, smallest, blocks, warps, threads, sharedKiB * KiB),
            row.Cooperative);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Table_Rows_AreDistinctAndOldestFirst()
    {
        // SharedMemoryLimitArchitecture names the first row with the smallest limit, the oldest one
        Assert.Equal(12, GpuArchitectureLimits.Table.Length);
        Assert.Equal(
            GpuArchitectureLimits.Table.OrderBy(r => r.Major).ThenBy(r => r.Minor),
            GpuArchitectureLimits.Table
        );
        Assert.Equal(
            GpuArchitectureLimits.Table.Length,
            GpuArchitectureLimits.Table.Select(r => (r.Major, r.Minor)).Distinct().Count()
        );
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("sm_107a")]
    [InlineData("compute_107,sm_107")]
    public void Resolve_TargetHasOnlyComputeCapability107_RaisesLimitAllowingOversized(string setting)
    {
        var limits = GpuArchitectureLimits.Resolve(setting);

        Assert.Equal(227 * KiB, limits.MaxSharedMemoryPerBlockOptIn);
        Assert.Equal("sm_107", limits.SharedMemoryLimitArchitecture);
        Assert.Equal(327 * KiB, limits.MaxSharedMemoryPerBlockAllowingOversized);
        Assert.Equal("sm_107", limits.OversizedSharedMemoryLimitArchitecture);
        Assert.False(limits.HasNoOversizedTarget);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(null, 99 * KiB, "sm_86")]
    [InlineData("compute_100,sm_100", 227 * KiB, "sm_100")]
    [InlineData("sm_107", 99 * KiB, "sm_120")]
    public void Resolve_ArchitecturesWithoutOversizedAcrossAllTargets_LeavesLimitUnchanged(
        string? setting,
        int expectedBytes,
        string expectedArch)
    {
        var limits = GpuArchitectureLimits.Resolve(setting);

        Assert.Equal(expectedBytes, limits.MaxSharedMemoryPerBlockOptIn);
        Assert.Equal(expectedBytes, limits.MaxSharedMemoryPerBlockAllowingOversized);
        Assert.Equal(expectedArch, limits.SharedMemoryLimitArchitecture);
        Assert.Equal(expectedArch, limits.OversizedSharedMemoryLimitArchitecture);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Table_OversizedConfiguration_IsPresentOnlyOnComputeCapability107()
    {
        var row107 = Assert.Single(GpuArchitectureLimits.Table, static r => r.Major == 10 && r.Minor == 7);
        Assert.Equal(227 * KiB, row107.MaxSharedMemoryPerBlockOptIn);
        Assert.Equal(327 * KiB, row107.MaxOversizedSharedMemoryPerBlock);

        foreach (var row in GpuArchitectureLimits.Table)
        {
            if (row.Major == 10 && row.Minor == 7)
            {
                continue;
            }

            Assert.Equal(0, row.MaxOversizedSharedMemoryPerBlock);
        }
    }

    // The largest limit over the target GPUs, and whether the fatbin carries PTX (#1180)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(null, 227 * KiB, 327 * KiB, true)]
    [InlineData("compute_86,sm_86", 99 * KiB, 99 * KiB, false)]
    [InlineData("compute_80,sm_80;compute_86,sm_86", 163 * KiB, 163 * KiB, false)]
    [InlineData("compute_107,sm_107", 227 * KiB, 327 * KiB, false)]
    [InlineData("compute_86,compute_86", 227 * KiB, 327 * KiB, true)]
    // Architecture-specific PTX runs on its own compute capability only; family-specific PTX on newer minor versions
    [InlineData("compute_90a,compute_90a", 227 * KiB, 227 * KiB, false)]
    [InlineData("compute_100f,compute_100f", 227 * KiB, 327 * KiB, true)]
    [InlineData("compute_130,sm_130", 0, 0, false)]
    public void Resolve_AnyTargetLimits_TakeTheLargestAndSeePtx(string? setting, int optIn, int oversized, bool hasPtx)
    {
        var limits = GpuArchitectureLimits.Resolve(setting);

        Assert.Equal(optIn, limits.MaxSharedMemoryPerBlockOptInAnyTarget);
        Assert.Equal(oversized, limits.MaxSharedMemoryPerBlockAllowingOversizedAnyTarget);
        Assert.Equal(hasPtx, limits.HasPtx);
    }

    // The compute capabilities whose cooperative capacity a launch checks: one for each that no other covers, and none
    // for one without a confirmed number of multiprocessors (#799)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(null, new[] { "sm_86", "sm_121" })]
    [InlineData("compute_86,sm_86", new[] { "sm_86" })]
    [InlineData("compute_75,compute_75", new[] { "sm_75", "sm_121" })]
    [InlineData("compute_80,sm_80", new[] { "sm_86" })]
    [InlineData("sm_90a", new[] { "sm_90" })]
    [InlineData("compute_90,sm_90;compute_103a,sm_103a", new[] { "sm_90" })]
    [InlineData("compute_120,sm_120", new[] { "sm_121" })]
    [InlineData("sm_100a", new string[0])]
    [InlineData("compute_87,sm_87", new string[0])]
    [InlineData("compute_130,sm_130", new string[0])]
    public void PlanCooperativeChecks_Setting_TakesTheCapacitiesNoOtherCovers(string? setting, string[] expected)
    {
        var checks = GpuArchitectureLimits.Resolve(setting).PlanCooperativeChecks();

        Assert.Equal(expected, checks.Select(static row => row.Name).ToArray());
    }

    // The plan leaves rows out: whatever the block, the rows that stay give the smallest capacity of all of them
    // mutant: CooperativeCapacity.Covers without one of its comparisons
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PlanCooperativeChecks_EveryBlock_KeepsTheSmallestCapacity()
    {
        foreach (var setting in (string[])["compute_75,compute_75", "compute_80,sm_80", "compute_86,compute_86"])
        {
            var limits = GpuArchitectureLimits.Resolve(setting);
            var checks = limits.PlanCooperativeChecks();
            foreach (var threads in (int[])[1, 32, 33, 64, 96, 97, 128, 256, 512, 1000, 1024])
            {
                foreach (var shared in (int[])[0, 1024, 4000, 8192, 32768, 65536])
                {
                    Assert.Equal(Smallest(limits.Architectures.ToArray(), threads, shared),
                        Smallest(checks.ToArray(), threads, shared));
                }
            }
        }
    }

    private static long Smallest(GpuArchitecture[] rows, int threads, int shared) => rows
        .Where(static row => row.Cooperative.MaxMultiprocessors > 0)
        .Min(row => row.Cooperative.GetBlocksPerMultiprocessor(threads, shared) * row.Cooperative.MaxMultiprocessors);

    private static string[] Versions(TargetLimits limits) =>
        limits.Architectures.Select(row => $"{row.Major}.{row.Minor}").ToArray();
}
