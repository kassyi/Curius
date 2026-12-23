using Kassyi.Curius.Cuda;

namespace Kassyi.Curius.Compiler.Targets;

/// <summary>
/// The shared memory limit per block of each compute capability, and the limit of the GPUs a
/// <c>CuriusTargetArchitectures</c> setting may run on.
/// </summary>
/// <remarks>
/// The values are those of the CUDA Programming Guide ("Compute Capabilities", the maximum amount of shared memory per
/// thread block with opt-in). On 10.7, 327 KB is an oversized mode that requires a function attribute, so an unmarked
/// kernel's limit is 227 KB (Table 35, footnote [5]). The 12.x column of the guide covers 12.0 and 12.1, the members
/// of the compute_120f family.
/// <para>
/// The cooperative capacity takes the resident blocks, warps and threads and the shared memory per multiprocessor from
/// the same table of the guide, and the multiprocessors of the full chip from the architecture whitepapers of NVIDIA
/// (TU102, GA100, GA102, AD102, GH100, GB202, Blackwell Ultra, GB10): no product has more. The smallest GPUs are
/// the T400 and the RTX A400 (6 multiprocessors each) and the RTX Spark N1X with 5120 cores (40 multiprocessors). A
/// compute capability without a confirmed number for the full chip is not checked.
/// </para>
/// </remarks>
internal static class GpuArchitectureLimits
{
    private const int KiB = 1024;

    /// <summary>The compute capabilities whose limits Curius knows, oldest first.</summary>
    public static ImmutableArray<GpuArchitecture> Table { get; } = ImmutableArray.Create<GpuArchitecture>(
        new(7, 5, 64 * KiB, Cooperative: new(72, 6, 16, 32, 1024, 64 * KiB)),
        new(8, 0, 163 * KiB, Cooperative: new(128, 0, 32, 64, 2048, 164 * KiB)),
        new(8, 6, 99 * KiB, Cooperative: new(84, 6, 16, 48, 1536, 100 * KiB)),
        new(8, 7, 163 * KiB, IsTegra: true),
        new(8, 9, 99 * KiB, Cooperative: new(144, 0, 24, 48, 1536, 100 * KiB)),
        new(9, 0, 227 * KiB, Cooperative: new(144, 0, 32, 64, 2048, 228 * KiB)),
        new(10, 0, 227 * KiB),
        new(10, 3, 227 * KiB, Cooperative: new(160, 0, 32, 64, 2048, 228 * KiB)),
        // 327 KB on 10.7 needs the oversized shared memory mode of the function; an unmarked kernel's limit is 227 KB
        // (Programming Guide Table 35, footnote [5]). The oversized column is used only for kernels with
        // [GpuKernel(AllowOversizedSharedMemory = true)].
        new(10, 7, 227 * KiB, MaxOversizedSharedMemoryPerBlock: 327 * KiB),
        new(11, 0, 227 * KiB),
        new(12, 0, 99 * KiB, Cooperative: new(192, 0, 24, 48, 1536, 100 * KiB)),
        new(12, 1, 99 * KiB, Cooperative: new(48, 40, 24, 48, 1536, 100 * KiB))
    );

    /// <summary>
    /// The limits of every GPU the fatbin built from <paramref name="targetArchitectures"/> may run on; an empty
    /// setting stands for <see cref="CudaArchitectureList.DefaultTargetArchitectures"/>. Invalid entries are skipped
    /// (the build reports them as CURI5004).
    /// </summary>
    /// <remarks>Which GPUs run each <c>-gencode</c> code: <see cref="GencodeTarget.Runs"/>.</remarks>
    public static TargetLimits Resolve(string? targetArchitectures)
    {
        var text = targetArchitectures is { } setting && !string.IsNullOrWhiteSpace(setting)
            ? setting
            : CudaArchitectureList.DefaultTargetArchitectures;
        var reached = new HashSet<GpuArchitecture>();
        var unknown = ImmutableArray.CreateBuilder<string>();
        var hasPtx = false;
        var rest = text.AsSpan();
        while (CudaArchitectureList.TryReadEntry(ref rest, out var entry))
        {
            var count = CudaArchitectureList.ReadGencodes(entry, out var first, out var second);
            if (count >= 1)
            {
                Reach(first.Code, reached, unknown, ref hasPtx);
            }

            if (count == 2)
            {
                Reach(second.Code, reached, unknown, ref hasPtx);
            }
        }

        return Combine(reached, unknown.ToImmutable(), hasPtx);
    }

    // Adds the rows that run the code; records the code when its own compute capability is not a row
    private static void Reach(string code, HashSet<GpuArchitecture> reached, ImmutableArray<string>.Builder unknown,
        ref bool hasPtx)
    {
        var target = GencodeTarget.Read(code);
        // Architecture-specific PTX runs on its own compute capability only, so it reaches no GPU newer than the table
        hasPtx |= target is { IsPtx: true, Suffix: not 'a' };
        if (target is not { } known || !IsInTable(known.Major, known.Minor))
        {
            if (!unknown.Contains(code))
            {
                unknown.Add(code);
            }
        }

        if (target is { } runnable)
        {
            Table
                .AsStackEnumerable()
                .Where(runnable, static (row, gencode) => gencode.Runs(row))
                .AddTo(reached);
        }
    }

    private static bool IsInTable(int major, int minor) => Table
        .AsStackEnumerable()
        .Any((major, minor), static (row, version) => row.Major == version.major && row.Minor == version.minor);

    private static TargetLimits Combine(HashSet<GpuArchitecture> reached, ImmutableArray<string> unknown, bool hasPtx)
    {
        var rows = ImmutableArray.Create(Table
            .AsStackEnumerable()
            .Where(reached, static (row, set) => set.Contains(row))
            .ToArray()
        );
        if (rows.IsEmpty)
        {
            return new TargetLimits(
                ImmutableArray<GpuArchitecture>.Empty.AsEquatableArray(),
                0,
                unknown.AsEquatableArray(),
                0,
                hasPtx
            );
        }

        var optInMin = rows
            .AsStackEnumerable()
            .Select(static row => row.MaxSharedMemoryPerBlockOptIn)
            .Min();

        var oversizedMin = rows
            .AsStackEnumerable()
            .Select(static row => row.MaxOversizedSharedMemoryPerBlock > row.MaxSharedMemoryPerBlockOptIn
                ? row.MaxOversizedSharedMemoryPerBlock
                : row.MaxSharedMemoryPerBlockOptIn)
            .Min();

        return new TargetLimits(
            rows.AsEquatableArray(),
            optInMin,
            unknown.AsEquatableArray(),
            oversizedMin,
            hasPtx
        );
    }
}
