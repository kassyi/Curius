#nullable enable

using System.Buffers.Binary;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Tests of <see cref="HostCoreLayout"/>, which places the threads of the host subtree on the cores of a machine, and
/// of the readers that give it the topology.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-layout</b>: for a machine of one cache domain with eight cores (with and without SMT), two
/// domains of 6 + 6 and of 8 + 4 cores, four cores, three and two cores and no core, the caller, leaf and pool
/// processors are the ones the rules name.</description></item>
/// <item><description><b>P-disjoint</b>: over random topologies, no logical processor serves two threads, no two
/// threads share a physical core, the caller is never processor 0, the leaf stays in one cache domain with the caller,
/// and the counts stay within their maximum.</description></item>
/// <item><description><b>P-order</b>: the order in which the topology lists its processors does not change the
/// layout.</description></item>
/// <item><description><b>P-parse</b>: CPU lists, the sysfs folder of a Linux machine and the buffer of
/// <c>GetLogicalProcessorInformationEx</c> give the cores and domains they describe, and malformed input is refused or
/// gives no topology.</description></item>
/// </list>
/// </para>
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class HostCoreLayoutTests
{
    // Core k of a machine with SMT holds the processors 2k and 2k + 1, as Windows numbers them
    private static HostTopology Machine(bool smt, params int[] coresPerDomain)
    {
        var processors = new List<HostProcessorInfo>();
        var core = 0;
        var processor = 0;
        for (var domain = 0; domain < coresPerDomain.Length; domain++)
        {
            for (var c = 0; c < coresPerDomain[domain]; c++)
            {
                processors.Add(new HostProcessorInfo(processor++, core, domain));
                if (smt)
                {
                    processors.Add(new HostProcessorInfo(processor++, core, domain));
                }

                core++;
            }
        }

        return new HostTopology(processors);
    }

    private static void AssertLayout(HostCoreLayout layout, int caller, int[] leaf, int[] pool)
    {
        Assert.Equal(caller, layout.CallerProcessor);
        Assert.Equal(leaf, layout.LeafWorkerProcessors);
        Assert.Equal(pool, layout.PoolProcessors);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Create_OneDomainOfEightCoresWithSmt_SplitsTheCoresAfterTheCaller()
    {
        var layout = HostCoreLayout.Create(Machine(true, 8));

        // Core 0 (processor 0) goes last; the leaf takes the larger half of the seven other cores
        AssertLayout(layout, 2, [4, 6, 8, 10], [12, 14, 0]);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Create_OneDomainOfEightCoresWithoutSmt_SplitsTheCoresAfterTheCaller()
    {
        var layout = HostCoreLayout.Create(Machine(false, 8));

        AssertLayout(layout, 1, [2, 3, 4, 5], [6, 7, 0]);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Create_TwoDomainsOfSixCores_PutsTheLeafOnTheFirstAndThePoolOnTheSecond()
    {
        var layout = HostCoreLayout.Create(Machine(true, 6, 6));

        AssertLayout(layout, 2, [4, 6, 8, 10, 0], [12, 14, 16, 18, 20, 22]);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Create_DomainsOfEightAndFourCores_PutsTheLeafOnTheLargerDomain()
    {
        // Listed smaller first: the larger domain still serves the leaf
        var layout = HostCoreLayout.Create(Machine(false, 4, 8));

        // The domain of processors 4 to 11 has eight cores; the caller takes its first, and the pool the four of the
        // other
        AssertLayout(layout, 4, [5, 6, 7, 8, 9], [0, 1, 2, 3]);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_FourCores_UsesTheThreeOthersWithTwoForTheLeaf()
    {
        var layout = HostCoreLayout.Create(Machine(false, 4));

        AssertLayout(layout, 1, [2, 3], [0]);
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, -1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [Scenario(TestScenario.Boundary)]
    public void Create_FewerThanFourCores_HasNoWorkersAndNoPool(int cores, int caller)
    {
        var layout = HostCoreLayout.Create(Machine(false, cores));

        AssertLayout(layout, caller, [], []);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_TwoCoresWithSmt_PutsTheCallerOnTheSecondCore()
    {
        var layout = HostCoreLayout.Create(Machine(true, 2));

        AssertLayout(layout, 2, [], []);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_ProcessorsBeyondTheMaskOfOneGroup_AreIgnored()
    {
        var layout = HostCoreLayout.Create(Machine(false, 100));

        Assert.All(
            layout.LeafWorkerProcessors.Concat(layout.PoolProcessors).Append(layout.CallerProcessor),
            processor => Assert.InRange(processor, 0, 63));
        Assert.Equal(HostCoreLayout.ProductionLeafWorkers, layout.LeafWorkerProcessors.Length);
        Assert.Equal(HostCoreLayout.ProductionPoolThreads, layout.PoolProcessors.Length);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_ProcessorsAboveTheMaskOfOneGroup_AreNeverNamed()
    {
        // Processors 60 to 71: only 60 to 63 fit the 64-bit mask that HostThreadAffinity pins with
        var topology = new HostTopology(
            Enumerable.Range(60, 12).Select(processor => new HostProcessorInfo(processor, processor, 0)).ToArray());

        var layout = HostCoreLayout.Create(topology);

        AssertLayout(layout, 60, [61, 62], [63]);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_SmallerMaximums_TakeFewerThreads()
    {
        var layout = HostCoreLayout.Create(Machine(true, 6, 6), maxLeafWorkers: 2, maxPoolThreads: 3);

        AssertLayout(layout, 2, [4, 6], [12, 14, 16]);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Unpinned_GivesTheCountsWithNoProcessor()
    {
        var layout = HostCoreLayout.Unpinned(3, 2);

        AssertLayout(layout, -1, [-1, -1, -1], [-1, -1]);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Create_SingleDomainTopologyOfTheProcessorCount_IsTheFallbackLayout()
    {
        var layout = HostCoreLayout.Create(HostTopology.SingleDomain(8));

        AssertLayout(layout, 1, [2, 3, 4, 5], [6, 7, 0]);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Detect_ThisMachine_GivesDisjointProcessorsOffProcessorZero()
    {
        var layout = HostCoreLayout.Detect();

        AssertDisjoint(layout, null);
        if (HostThreadAffinity.TryGetProcessMask(out var allowed))
        {
            // Run under a narrowed set (start /affinity, taskset), every thread stays inside it
            int[] used = [layout.CallerProcessor, .. layout.LeafWorkerProcessors, .. layout.PoolProcessors];
            Assert.All(used, p => Assert.True(p < 0 || ((allowed >> p) & 1UL) != 0, $"Processor {p} is not allowed."));
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Restrict_MaskOfSomeProcessors_KeepsExactlyThoseAndTheirCoresAndDomains()
    {
        var topology = Machine(true, 6, 6);
        // Processors 2, 3 and 8 to 12; bit 63 names a processor this machine does not have
        const ulong Allowed = 0b1_1111_0000_1100UL | (1UL << 63);

        var restricted = topology.Restrict(Allowed);

        HostProcessorInfo[] expected =
        [
            new(2, 1, 0), new(3, 1, 0), new(8, 4, 0), new(9, 4, 0), new(10, 5, 0), new(11, 5, 0), new(12, 6, 1)
        ];
        Assert.Equal(expected, restricted.Processors);
        Assert.Empty(topology.Restrict(0).Processors);
        Assert.Equal(topology.Processors, topology.Restrict(ulong.MaxValue).Processors);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_RandomTopologies_NeverSharesAProcessorOrUsesProcessorZeroForTheCaller()
    {
        var random = new Random(0x2846);
        for (var trial = 0; trial < 2000; trial++)
        {
            var domains = random.Next(1, 4);
            var cores = new int[domains];
            for (var d = 0; d < domains; d++)
            {
                cores[d] = random.Next(0, 14);
            }

            var topology = Machine(random.Next(2) == 0, cores);
            var maxLeaf = random.Next(0, 8);
            var maxPool = random.Next(0, 8);

            var layout = HostCoreLayout.Create(topology, maxLeaf, maxPool);

            AssertDisjoint(layout, topology);
            Assert.True(layout.LeafWorkerProcessors.Length <= maxLeaf);
            Assert.True(layout.PoolProcessors.Length <= maxPool);
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_ProcessorsListedInReverse_GiveTheSameLayout()
    {
        var topology = Machine(true, 6, 6);
        var reversed = new HostTopology([.. topology.Processors.Reverse()]);

        var expected = HostCoreLayout.Create(topology);
        var actual = HostCoreLayout.Create(reversed);

        AssertLayout(actual, expected.CallerProcessor, expected.LeafWorkerProcessors, expected.PoolProcessors);
    }

    // No processor twice; no core twice; the caller off processor 0; the leaf with the
    // caller in one cache domain
    private static void AssertDisjoint(HostCoreLayout layout, HostTopology? topology)
    {
        var used = layout.LeafWorkerProcessors.Concat(layout.PoolProcessors).ToList();
        if (layout.CallerProcessor >= 0)
        {
            used.Add(layout.CallerProcessor);
            Assert.NotEqual(0, layout.CallerProcessor);
        }

        Assert.Equal(used.Count, used.Distinct().Count());
        Assert.All(used, processor => Assert.InRange(processor, 0, 63));
        if (topology is null)
        {
            return;
        }

        var byProcessor = topology.Processors.ToDictionary(p => p.Processor);
        var cores = used.Select(p => byProcessor[p].Core).ToList();
        Assert.Equal(cores.Count, cores.Distinct().Count());
        if (layout.CallerProcessor >= 0)
        {
            var domain = byProcessor[layout.CallerProcessor].CacheDomain;
            Assert.All(layout.LeafWorkerProcessors, p => Assert.Equal(domain, byProcessor[p].CacheDomain));
        }

        // The first thread of each core serves the pool and the leaf
        Assert.All(
            layout.LeafWorkerProcessors.Concat(layout.PoolProcessors),
            p => Assert.Equal(
                p,
                topology.Processors.Where(q => q.Core == byProcessor[p].Core).Min(q => q.Processor)));
    }

    [Theory]
    [InlineData("0-5,12-17", new[] { 0, 1, 2, 3, 4, 5, 12, 13, 14, 15, 16, 17 })]
    [InlineData("3", new[] { 3 })]
    [InlineData("0,8\n", new[] { 0, 8 })]
    [InlineData(" 2-3 , 7 ", new[] { 2, 3, 7 })]
    [InlineData("", new int[0])]
    [Scenario(TestScenario.HappyPath)]
    public void ParseCpuList_ValidList_GivesItsNumbers(string text, int[] expected)
    {
        Assert.Equal(expected, HostTopologyReader.ParseCpuList(text));
    }

    [Theory]
    [InlineData("5-3")]
    [InlineData("a")]
    [InlineData("1,,2")]
    [InlineData("-1")]
    [InlineData("0-99999")]
    [InlineData("1-")]
    [Scenario(TestScenario.SadPath)]
    public void ParseCpuList_MalformedList_Throws(string text)
    {
        Assert.Throws<FormatException>(() => HostTopologyReader.ParseCpuList(text));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void TryReadLinux_FolderOfFourProcessors_GivesItsCoresAndDomains()
    {
        var root = Path.Combine(Path.GetTempPath(), "HostCoreLayoutTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            // cpu0 and cpu2 are siblings, cpu1 and cpu3 are siblings; cpu0..cpu1 share one level 3 cache, cpu2..cpu3 another
            WriteCpu(root, 0, "0,2", "0-1");
            WriteCpu(root, 1, "1,3", "0-1");
            WriteCpu(root, 2, "0,2", "2-3");
            WriteCpu(root, 3, "1,3", "2-3");
            Directory.CreateDirectory(Path.Combine(root, "cpufreq"));

            var topology = HostTopologyReader.TryReadLinux(root);

            Assert.NotNull(topology);
            var infos = topology.Processors.OrderBy(p => p.Processor).ToArray();
            Assert.Equal(
                [
                    new HostProcessorInfo(0, 0, 0),
                    new HostProcessorInfo(1, 1, 0),
                    new HostProcessorInfo(2, 0, 2),
                    new HostProcessorInfo(3, 1, 2)
                ],
                infos);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void TryReadLinux_FolderThatDoesNotExist_GivesNoTopology()
    {
        var root = Path.Combine(Path.GetTempPath(), "HostCoreLayoutTests-" + Guid.NewGuid().ToString("N"));

        Assert.Null(HostTopologyReader.TryReadLinux(root));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void TryReadLinux_ListThatIsNotACpuList_Throws()
    {
        var root = Path.Combine(Path.GetTempPath(), "HostCoreLayoutTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteCpu(root, 0, "garbage", "0");

            Assert.Throws<FormatException>(() => HostTopologyReader.TryReadLinux(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void WriteCpu(string root, int processor, string siblings, string sharing)
    {
        var cpu = Path.Combine(root, "cpu" + processor);
        Directory.CreateDirectory(Path.Combine(cpu, "topology"));
        Directory.CreateDirectory(Path.Combine(cpu, "cache", "index3"));
        File.WriteAllText(Path.Combine(cpu, "topology", "thread_siblings_list"), siblings + "\n");
        File.WriteAllText(Path.Combine(cpu, "cache", "index3", "shared_cpu_list"), sharing + "\n");
    }

    // One entry of GetLogicalProcessorInformationEx: Relationship, Size, then the payload
    private static byte[] CoreEntry(ulong mask, ushort group = 0)
    {
        var entry = new byte[8 + 24 + 16];
        BinaryPrimitives.WriteInt32LittleEndian(entry, 0);
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(4), entry.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(8 + 22), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(8 + 24), mask);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(8 + 32), group);
        return entry;
    }

    private static byte[] CacheEntry(byte level, ulong mask)
    {
        var entry = new byte[8 + 32 + 16];
        BinaryPrimitives.WriteInt32LittleEndian(entry, 2);
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(4), entry.Length);
        entry[8] = level;
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(8 + 30), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(8 + 32), mask);
        return entry;
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ParseWindowsBuffer_CoresAndCaches_GivesTheCoresAndTheL3Domains()
    {
        // Cores {0,1}, {2,3}, {4,5}, {6,7}; a level 2 cache that must be ignored; level 3 cache domains {0..3} and {4..7}
        var buffer = new[]
        {
            CoreEntry(0b0000_0011), CoreEntry(0b0000_1100), CoreEntry(0b0011_0000), CoreEntry(0b1100_0000),
            CacheEntry(2, 0b0000_0011), CacheEntry(3, 0b0000_1111), CacheEntry(3, 0b1111_0000)
        }.SelectMany(entry => entry).ToArray();

        var topology = HostTopologyReader.ParseWindowsBuffer(buffer);

        Assert.NotNull(topology);
        var infos = topology.Processors.OrderBy(p => p.Processor).ToArray();
        Assert.Equal(8, infos.Length);
        Assert.Equal([0, 0, 1, 1, 2, 2, 3, 3], infos.Select(p => p.Core));
        Assert.Equal([0, 0, 0, 0, 1, 1, 1, 1], infos.Select(p => p.CacheDomain));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ParseWindowsBuffer_NoL3Entry_PutsEveryProcessorInOneDomain()
    {
        var buffer = CoreEntry(0b0001).Concat(CoreEntry(0b0010)).ToArray();

        var topology = HostTopologyReader.ParseWindowsBuffer(buffer);

        Assert.NotNull(topology);
        Assert.All(topology.Processors, p => Assert.Equal(0, p.CacheDomain));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ParseWindowsBuffer_OtherProcessorGroup_IsIgnored()
    {
        var buffer = CoreEntry(0b0001).Concat(CoreEntry(0b0010, group: 1)).ToArray();

        var topology = HostTopologyReader.ParseWindowsBuffer(buffer);

        Assert.NotNull(topology);
        Assert.Equal([0], topology.Processors.Select(p => p.Processor));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ParseWindowsBuffer_EntryRunningPastTheBuffer_Throws()
    {
        var buffer = CoreEntry(0b0001).AsSpan(0, 20).ToArray();

        Assert.Throws<FormatException>(() => HostTopologyReader.ParseWindowsBuffer(buffer));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ParseWindowsBuffer_EmptyBuffer_GivesNoTopology()
    {
        Assert.Null(HostTopologyReader.ParseWindowsBuffer([]));
    }
}
