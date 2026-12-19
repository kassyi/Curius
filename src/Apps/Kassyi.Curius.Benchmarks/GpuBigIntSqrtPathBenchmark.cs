using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Kassyi.Curius.Runtime.Interop;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;

namespace Kassyi.Curius.Benchmarks;

/// <summary>
/// Compares the two inverse-square-root paths behind <c>GpuBigIntDivRem.Sqrt</c> across the NTT
/// transform-length doubling boundaries: full-precision ladder vs host-driven precision doubling
/// (<c>arithmetic sqrt-path</c>, Part of #2225).
/// </summary>
/// <remarks>
/// <para>
/// For a <c>2r</c>-word radicand with MSB set, <c>GpuBigIntDivRem.Sqrt</c> runs <c>SqrtFloor</c> with
/// <c>n = r + 1</c> top words and <c>m = ceil(r / 2)</c> margin words (<c>GpuBigIntDivRem.SqrtFloorMarginWords(r)</c>).
/// In the ladder path, the widest product of the last level has <c>2r + 3</c> words for an even <c>r</c> and
/// <c>2r + 4</c> for an odd one, and the transform length is the smallest power of two <c>M</c> that holds it.
/// </para>
/// <para>
/// Each case times the whole <c>Sqrt</c> call, end to end: the products, the correction and the shifts around the
/// inverse square root are the same on both paths, so the difference between the paths is the inverse square root.
/// </para>
/// <para>
/// The 26 measured <see cref="RootWords"/> values are the pairs <c>(r, r + 1)</c>, <c>r = M / 2 - 2</c>, bracketing
/// the 13 doubling boundaries from <c>M = 256</c> (<c>r = 126</c>) to <c>M = 1048576</c> (<c>r = 524286</c>). The
/// pair <c>(262142, 262143)</c> brackets the default of
/// <see cref="GpuWorkspace.SqrtPrecisionDoublingThresholdWords"/>.
/// </para>
/// </remarks>
[Config(typeof(SqrtPathBenchmarkConfig))]
public class GpuBigIntSqrtPathBenchmark : IDisposable
{
    private sealed class SqrtPathBenchmarkConfig : ManualConfig
    {
        public SqrtPathBenchmarkConfig() =>
            AddJob(Job.Default
                .WithToolchain(InProcessEmitToolchain.Instance)
                .WithWarmupCount(3)
                .WithIterationCount(10)
                .AsDefault());
    }

    private static readonly int[] s_boundaryRootWords =
    [
        126, 127,
        254, 255,
        510, 511,
        1022, 1023,
        2046, 2047,
        4094, 4095,
        8190, 8191,
        16382, 16383,
        32766, 32767,
        65534, 65535,
        131070, 131071,
        262142, 262143,
        524286, 524287,
    ];

    private GpuKernelLoader.CudaContextScope? _scope;
    private GpuWorkspace? _workspace;
    private GpuBigUInt? _operand;
    private GpuBigUInt? _result;

    /// <summary>Gets the root word counts on both sides of the 13 NTT doubling boundaries.</summary>
    internal static IReadOnlyList<int> BoundaryRootWords => s_boundaryRootWords;

    /// <summary>Gets or sets the root word count <c>r</c>; the radicand has <c>2r</c> words with MSB set.</summary>
    [ParamsSource(nameof(RootWordsValues))]
    public int RootWords { get; set; }

    /// <summary>
    /// Gets or sets whether the inverse square root is forced to the full-precision ladder
    /// (<see langword="true"/>: threshold <see cref="int.MaxValue"/>) or precision doubling
    /// (<see langword="false"/>: threshold <c>0</c>).
    /// </summary>
    [Params(true, false)]
    public bool Ladder { get; set; }

    /// <summary>Gets the measured root word counts for BenchmarkDotNet parameter expansion.</summary>
    public static IEnumerable<int> RootWordsValues() => s_boundaryRootWords;

    /// <summary>
    /// Maps <see cref="Ladder"/> to <see cref="GpuWorkspace.SqrtPrecisionDoublingThresholdWords"/>.
    /// </summary>
    internal static int ThresholdWordsFor(bool ladder) => ladder ? int.MaxValue : 0;

    /// <summary>
    /// Computes the transform length <c>M</c> of the ladder's last level for a root of <paramref name="rootWords"/>
    /// words with the helpers <c>GpuMath</c> itself uses: <c>SqrtFloor</c> passes the top <c>r + 1</c> words and
    /// <c>SqrtFloorMarginWords(r)</c> margin words to the ladder.
    /// </summary>
    internal static int LadderTransformLength(int rootWords)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rootWords, 1);
        var marginWords = GpuBigIntDivRem.SqrtFloorMarginWords(rootWords);
        return InverseSqrtLadderSchedule.Build(rootWords + 1, marginWords).Levels[^1].Length;
    }

    [GlobalSetup]
    public void Setup()
    {
        try
        {
            _scope = new GpuKernelLoader.CudaContextScope();
            var workspace = new GpuWorkspace(Math.Max(4096, 2 * RootWords));
            workspace.SqrtPrecisionDoublingThresholdWords = ThresholdWordsFor(Ladder);
            _workspace = workspace;

            // Seeded random operand of 2 * RootWords words with its top bit set, so the root fills RootWords words.
            var random = new Random(2225);
            _operand = new GpuBigUInt(workspace, RandomWords(random, 2 * RootWords));
            _result = new GpuBigUInt(workspace, RootWords);

            // One run before the measurement proves that the threshold selects the path this case is named after.
            var doublingRunsBefore = workspace.InverseSqrtDoublingRuns;
            Sqrt();
            var ranDoubling = workspace.InverseSqrtDoublingRuns != doublingRunsBefore;
            if (ranDoubling == Ladder)
            {
                throw new InvalidOperationException(
                    $"Ladder={Ladder} at {RootWords} root words ran the other inverse square root path.");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Dispose();
            throw;
        }
    }

    [GlobalCleanup]
    public void Cleanup() => Dispose();

    /// <summary>Computes the integer square root of the <c>2r</c>-word operand into an <c>r</c>-word buffer.</summary>
    [Benchmark]
    public void Sqrt()
    {
        var workspace = _workspace ?? throw new InvalidOperationException("The benchmark is not set up.");
        GpuBigIntDivRem.Sqrt(Buffer(_operand), Buffer(_result));
        CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(workspace.Stream));

        GpuKernelLoader.ThrowIfDeviceError();
    }

    public void Dispose()
    {
        _result?.Dispose();
        _operand?.Dispose();
        _workspace?.Dispose();
        _scope?.Dispose();
        _result = null;
        _operand = null;
        _workspace = null;
        _scope = null;
        GC.SuppressFinalize(this);
    }

    private static GpuBigUInt Buffer(GpuBigUInt? buffer) =>
        buffer ?? throw new InvalidOperationException("The benchmark is not set up.");

    private static uint[] RandomWords(Random random, int count)
    {
        var words = new uint[count];
        for (var i = 0; i < count; i++)
        {
            words[i] = (uint)random.NextInt64(0, 1L << 32);
        }

        words[^1] |= 0x8000_0000u;
        return words;
    }
}
