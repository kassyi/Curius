using System.Globalization;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Reads the cores and L3 cache domains of the machine: <c>GetLogicalProcessorInformationEx</c> on Windows, the
/// <c>/sys/devices/system/cpu</c> files on Linux. It never pins anything.
/// </summary>
internal static unsafe class HostTopologyReader
{
    private const string LinuxCpuDirectory = "/sys/devices/system/cpu";

    // The processors HostThreadAffinity can pin: one 64-bit mask of the current group
    private const int MaxProcessor = 63;

    private const int RelationProcessorCore = 0;
    private const int RelationCache = 2;
    private const int CacheLevel3 = 3;

    /// <summary>
    /// Reads the topology of this machine; <see langword="null"/> when the system gives no usable one.
    /// </summary>
    public static HostTopology? TryRead()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return TryReadWindows();
            }

            if (OperatingSystem.IsLinux())
            {
                return TryReadLinux(LinuxCpuDirectory);
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException
                                              or IOException or UnauthorizedAccessException or FormatException)
        {
            // The topology only places threads; a machine that cannot describe itself gets the single-domain layout
            return null;
        }

        return null;
    }

    /// <summary>
    /// Parses a Linux CPU list (<c>0-5,12-17</c>) into the numbers it names.
    /// </summary>
    /// <exception cref="FormatException">The text is not a CPU list.</exception>
    public static int[] ParseCpuList(ReadOnlySpan<char> text)
    {
        var numbers = new List<int>();
        text = text.Trim();
        while (!text.IsEmpty)
        {
            var comma = text.IndexOf(',');
            var item = (comma < 0 ? text : text[..comma]).Trim();
            text = comma < 0 ? default : text[(comma + 1)..];
            var dash = item.IndexOf('-');
            if (dash < 0)
            {
                numbers.Add(ParseNumber(item));
                continue;
            }

            var first = ParseNumber(item[..dash]);
            var last = ParseNumber(item[(dash + 1)..]);
            if (last < first || last - first > 4096)
            {
                throw new FormatException("A CPU list range runs backwards or is far too long.");
            }

            for (var number = first; number <= last; number++)
            {
                numbers.Add(number);
            }
        }

        return [.. numbers];
    }

    /// <summary>
    /// Builds the topology from the buffer that <c>GetLogicalProcessorInformationEx</c> filled for
    /// <c>RelationAll</c>: one entry per core (its SMT siblings) and one per cache. Only group 0 is read.
    /// </summary>
    /// <exception cref="FormatException">An entry runs past the buffer.</exception>
    public static HostTopology? ParseWindowsBuffer(ReadOnlySpan<byte> buffer)
    {
        var coreMasks = new List<ulong>();
        var domainMasks = new List<ulong>();
        var offset = 0;
        while (offset + 8 <= buffer.Length)
        {
            var relationship = BitConverter.ToInt32(buffer[offset..]);
            var size = BitConverter.ToInt32(buffer[(offset + 4)..]);
            if (size < 8 || offset + size > buffer.Length)
            {
                throw new FormatException("A processor information entry runs past the buffer.");
            }

            var entry = buffer.Slice(offset, size);
            if (relationship == RelationProcessorCore)
            {
                // PROCESSOR_RELATIONSHIP: Flags, EfficiencyClass, 20 reserved bytes, GroupCount at 22,
                // GROUP_AFFINITY from 24
                AddGroupZeroMask(entry, groupCountOffset: 8 + 22, masksOffset: 8 + 24, coreMasks);
            }
            else if (relationship == RelationCache && entry[8] == CacheLevel3)
            {
                // CACHE_RELATIONSHIP: Level, Associativity, LineSize, CacheSize, Type, 18 reserved bytes,
                // GroupCount at 30, GROUP_AFFINITY from 32
                AddGroupZeroMask(entry, groupCountOffset: 8 + 30, masksOffset: 8 + 32, domainMasks);
            }

            offset += size;
        }

        var processors = new List<HostProcessorInfo>();
        for (var processor = 0; processor <= MaxProcessor; processor++)
        {
            var core = IndexOfMask(coreMasks, processor);
            if (core < 0)
            {
                continue;
            }

            // No L3 entry (a CPU that reports none) puts every processor in one domain
            processors.Add(new HostProcessorInfo(processor, core, Math.Max(IndexOfMask(domainMasks, processor), 0)));
        }

        return processors.Count == 0 ? null : new HostTopology(processors);
    }

    /// <summary>Builds the topology from the files of a <c>/sys/devices/system/cpu</c> folder.</summary>
    /// <exception cref="FormatException">A file holds no CPU list.</exception>
    public static HostTopology? TryReadLinux(string cpuDirectory)
    {
        if (!Directory.Exists(cpuDirectory))
        {
            return null;
        }

        var processors = new List<HostProcessorInfo>();
        foreach (var directory in Directory.EnumerateDirectories(cpuDirectory, "cpu*"))
        {
            var name = Path.GetFileName(directory.AsSpan());
            if (name.Length < 4
                || !int.TryParse(name[3..], NumberStyles.None, CultureInfo.InvariantCulture, out var processor)
                || processor > MaxProcessor)
            {
                continue;
            }

            var siblings = ReadList(Path.Combine(directory, "topology", "thread_siblings_list"));
            var sharing = ReadList(Path.Combine(directory, "cache", "index3", "shared_cpu_list"));
            // The lowest processor of a group names it, so that every member gets the same identifier
            var core = siblings is { Length: > 0 } ? LowestOf(siblings) : processor;
            var domain = sharing is { Length: > 0 } ? LowestOf(sharing) : 0;
            processors.Add(new HostProcessorInfo(processor, core, domain));
        }

        return processors.Count == 0 ? null : new HostTopology(processors);
    }

    private static int LowestOf(int[] numbers)
    {
        var lowest = numbers[0];
        for (var i = 1; i < numbers.Length; i++)
        {
            lowest = Math.Min(lowest, numbers[i]);
        }

        return lowest;
    }

    private static int[]? ReadList(string path) => File.Exists(path) ? ParseCpuList(File.ReadAllText(path)) : null;

    private static int ParseNumber(ReadOnlySpan<char> text) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : throw new FormatException("A CPU list holds a number that is not a processor.");

    private static void AddGroupZeroMask(
        ReadOnlySpan<byte> entry,
        int groupCountOffset,
        int masksOffset,
        List<ulong> masks)
    {
        var groupCount = BitConverter.ToUInt16(entry[groupCountOffset..]);
        for (var g = 0; g < groupCount; g++)
        {
            var at = masksOffset + (16 * g);
            if (at + 10 > entry.Length)
            {
                throw new FormatException("A group affinity runs past its entry.");
            }

            var mask = BitConverter.ToUInt64(entry[at..]);
            var group = BitConverter.ToUInt16(entry[(at + 8)..]);
            if (group == 0)
            {
                masks.Add(mask);
            }
        }
    }

    private static int IndexOfMask(List<ulong> masks, int processor)
    {
        for (var i = 0; i < masks.Count; i++)
        {
            if ((masks[i] >> processor & 1UL) != 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static HostTopology? TryReadWindows()
    {
        // RelationAll = 0xffff
        const int RelationAll = 0xffff;
        var length = 0;
        _ = GetLogicalProcessorInformationEx(RelationAll, null, ref length);
        if (length <= 0 || length > 1 << 22)
        {
            return null;
        }

        var buffer = new byte[length];
        fixed (byte* pointer = buffer)
        {
            if (GetLogicalProcessorInformationEx(RelationAll, pointer, ref length) == 0)
            {
                return null;
            }
        }

        return ParseWindowsBuffer(buffer.AsSpan(0, length));
    }

    // extern [DllImport], as HostThreadAffinity: the diagnostic audit compiles these sources without the
    // LibraryImport generator
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetLogicalProcessorInformationEx(
        int relationshipType,
        byte* buffer,
        ref int returnedLength);
}
