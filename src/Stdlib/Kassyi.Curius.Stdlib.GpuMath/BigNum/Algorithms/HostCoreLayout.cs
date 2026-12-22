namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Where the threads of the host subtree run: the processor of the caller, of each leaf worker and of each product
/// pool thread, as logical processor numbers (a negative number leaves a thread unpinned). It only names processors;
/// it never pins anything.
/// </summary>
/// <remarks>
/// The leaf keeps its workers with the caller on one L3 domain, and the product pool takes physical cores of
/// another, the first SMT thread of each. The caller is never logical processor 0, which takes the interrupts of the
/// system. With one L3 domain the leaf and the pool split its physical cores. With fewer than four physical cores
/// there are no workers and no pool.
/// </remarks>
internal sealed class HostCoreLayout
{
    /// <summary>The leaf workers of a production layout.</summary>
    public const int ProductionLeafWorkers = 5;

    /// <summary>The product pool threads of a production layout.</summary>
    public const int ProductionPoolThreads = 6;

    private const int MinCoresForWorkers = 4;

    /// <summary>
    /// Creates a layout from explicit processors, for a test or a caller that knows its machine.
    /// </summary>
    public HostCoreLayout(int callerProcessor, int[] leafWorkerProcessors, int[] poolProcessors)
    {
        CallerProcessor = callerProcessor;
        LeafWorkerProcessors = leafWorkerProcessors;
        PoolProcessors = poolProcessors;
    }

    /// <summary>Gets the processor of the caller of <c>Run</c>, or a negative number when none is fit.</summary>
    public int CallerProcessor { get; }

    /// <summary>Gets the processor of each leaf worker, in order.</summary>
    public int[] LeafWorkerProcessors { get; }

    /// <summary>Gets the processor of each product pool thread, in order.</summary>
    public int[] PoolProcessors { get; }

    /// <summary>
    /// A layout with <paramref name="leafWorkers"/> leaf workers and <paramref name="poolThreads"/> pool threads, none
    /// pinned.
    /// </summary>
    public static HostCoreLayout Unpinned(int leafWorkers, int poolThreads)
    {
        var leaf = new int[leafWorkers];
        var pool = new int[poolThreads];
        Array.Fill(leaf, -1);
        Array.Fill(pool, -1);
        return new HostCoreLayout(-1, leaf, pool);
    }

    /// <summary>
    /// Reads the topology of this machine and lays the production threads out on it. A topology the system does not
    /// give, or that has no processor, is taken as one cache domain of <see cref="Environment.ProcessorCount"/>
    /// processors. Only the processors this process may use are laid out.
    /// </summary>
    public static HostCoreLayout Detect()
    {
        var topology = HostTopologyReader.TryRead() ?? HostTopology.SingleDomain(Environment.ProcessorCount);
        // The system lists every processor of the machine. A worker pinned outside the processors the process was given
        // (taskset, a job object) fails on Windows and, on Linux, leaves the set the parent chose
        return Create(HostThreadAffinity.TryGetProcessMask(out var allowed) ? topology.Restrict(allowed) : topology);
    }

    /// <summary>Lays out the production number of threads on <paramref name="topology"/>.</summary>
    public static HostCoreLayout Create(HostTopology topology) =>
        Create(topology, ProductionLeafWorkers, ProductionPoolThreads);

    /// <summary>
    /// Lays out at most <paramref name="maxLeafWorkers"/> leaf workers and <paramref name="maxPoolThreads"/> pool
    /// threads on <paramref name="topology"/>.
    /// </summary>
    public static HostCoreLayout Create(HostTopology topology, int maxLeafWorkers, int maxPoolThreads)
    {
        var cores = GroupCores(topology);
        if (cores.Count < MinCoresForWorkers)
        {
            return new HostCoreLayout(PickCaller(cores, out _), [], []);
        }

        var domains = GroupDomains(cores);
        var leafDomain = domains[0];
        var caller = PickCaller(leafDomain, out var remaining);
        // The core with logical processor 0 goes last: it is where the interrupts of the system arrive
        if (domains.Count >= 2)
        {
            var leafCount = Math.Min(maxLeafWorkers, remaining.Count);
            return new HostCoreLayout(
                caller,
                FirstThreads(remaining, 0, leafCount),
                FirstThreads(domains[1], 0, Math.Min(maxPoolThreads, domains[1].Count)));
        }

        // One domain: the caller's core is out, and the rest is split, the leaf taking the larger half
        var leaf = Math.Min(maxLeafWorkers, (remaining.Count + 1) / 2);
        var pool = Math.Min(maxPoolThreads, remaining.Count - leaf);
        return new HostCoreLayout(caller, FirstThreads(remaining, 0, leaf), FirstThreads(remaining, leaf, pool));
    }

    private sealed record Core(int Id, int Domain, int[] Processors)
    {
        public int First => Processors[0];

        public bool HasProcessorZero => Processors[0] == 0;
    }

    private static List<Core> GroupCores(HostTopology topology)
    {
        var byId = new SortedDictionary<int, List<HostProcessorInfo>>();
        foreach (var info in topology.Processors)
        {
            if (info.Processor is < 0 or > 63)
            {
                // HostThreadAffinity pins one 64-bit mask
                continue;
            }

            if (!byId.TryGetValue(info.Core, out var members))
            {
                members = [];
                byId[info.Core] = members;
            }

            members.Add(info);
        }

        var cores = new List<Core>(byId.Count);
        foreach (var (id, members) in byId)
        {
            members.Sort(static (x, y) => x.Processor.CompareTo(y.Processor));
            var processors = new int[members.Count];
            for (var i = 0; i < processors.Length; i++)
            {
                processors[i] = members[i].Processor;
            }

            // Processors of one core with two domains cannot be; the first one names it
            cores.Add(new Core(id, members[0].CacheDomain, processors));
        }

        cores.Sort(static (x, y) => x.First.CompareTo(y.First));
        return cores;
    }

    // The domains from the largest, the lowest first processor breaking a tie; each as its cores in processor order
    private static List<List<Core>> GroupDomains(List<Core> cores)
    {
        var byDomain = new Dictionary<int, List<Core>>();
        foreach (var core in cores)
        {
            if (!byDomain.TryGetValue(core.Domain, out var members))
            {
                members = [];
                byDomain[core.Domain] = members;
            }

            members.Add(core);
        }

        var domains = new List<List<Core>>(byDomain.Values);
        domains.Sort(static (x, y) =>
            x.Count != y.Count ? y.Count.CompareTo(x.Count) : x[0].First.CompareTo(y[0].First));
        return domains;
    }

    // The caller takes the first thread of the first core that does not hold logical processor 0; the other cores
    // follow in order, with that one last. With no such core the caller is unpinned.
    private static int PickCaller(List<Core> cores, out List<Core> remaining)
    {
        remaining = [];
        var callerCore = -1;
        for (var i = 0; i < cores.Count; i++)
        {
            if (!cores[i].HasProcessorZero)
            {
                callerCore = i;
                break;
            }
        }

        Core? zeroCore = null;
        for (var i = 0; i < cores.Count; i++)
        {
            if (i == callerCore)
            {
                continue;
            }

            if (cores[i].HasProcessorZero)
            {
                zeroCore = cores[i];
            }
            else
            {
                remaining.Add(cores[i]);
            }
        }

        if (zeroCore is not null)
        {
            remaining.Add(zeroCore);
        }

        return callerCore < 0 ? -1 : cores[callerCore].First;
    }

    private static int[] FirstThreads(List<Core> cores, int start, int count)
    {
        var processors = new int[Math.Max(count, 0)];
        for (var i = 0; i < processors.Length; i++)
        {
            processors[i] = cores[start + i].First;
        }

        return processors;
    }
}
