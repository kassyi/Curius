#nullable enable
using Kassyi.Curius.Compiler.Targets;
using Kassyi.Curius.Runtime;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// The constant launch arguments that a generated launcher rejects on every path, reported when the project is built
/// (CURI0130, CURI0131; #1180). The analyzer runs on the compilation that the generator output joined, because the
/// launchers are generated.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class LaunchArgumentAnalyzerTests
{
    private const string Cases = "Analyzers/LaunchArgumentCases.cs";
    private const string ArchitecturesKey = "build_property.CuriusTargetArchitectures";

    // Fill has no static shared memory but the 4 bytes of the launch epoch; Staged has a 32 KB declaration as well, and
    // Grid the 4 bytes of the grid barrier
    private const string KernelSource = """
        using Kassyi.Curius.Core;

        public static partial class Kernels
        {
            [GpuKernel]
            public static void Fill(int[] data)
            {
                data[ThreadIndex.X] = 1;
            }

            [GpuKernel]
            public static void Staged(float[] data)
            {
                var tile = new SharedMemory<float>(8192);
                tile[0] = data[0];
                data[ThreadIndex.X] = (int)tile[0];
            }

            [GpuKernel(AllowOversizedSharedMemory = true)]
            public static void Big(int[] data)
            {
                data[ThreadIndex.X] = 1;
            }

            [GpuKernel(Cooperative = true)]
            public static void Grid(int[] data)
            {
                if (data.Length < 0)
                {
                    Gpu.SyncGrid();
                }

                data[ThreadIndex.X] = 1;
            }
        }

        """;

    // Each constant that the launch rejects is reported at its argument, the block of too many threads at the argument
    // list, on both dialects: the dimension limits are the same on every path
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task LaunchArgument_ConstantsOutOfRange_ReportAtTheArgument(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(Cases);

        var diagnostics = await RunAsync(source, dialect);

        Assert.Equal(
            [
                Range(source, "blockDimX: 2048"),
                Range(source, "blockDimZ: 66"),
                Range(source, "gridDimY: 70000"),
                Range(source, "gridDimX: 0"),
                Range(source, "(data, blockDimX: 64, blockDimY: 32)"),
                Range(source, "(data, blockDimX: 1024, blockDimY: 2, blockDimZ: z)"),
                Range(source, "gridDimX: uint.MaxValue"),
                Range(source, "gridDimX: 2147483648u"),
                Range(source, "gridDimX: unchecked((uint)-1)"),
                Range(source, "blockDimX: Wide"),
                Range(source, "blockDimX: 2049"),
                Range(source, "blockDimX: 4096"),
                Range(source, "blockDimZ: 67")
            ],
            diagnostics.Select(static d => ToRange(d)).ToArray());
        Assert.All(diagnostics, static d =>
        {
            Assert.Equal(CuriusDiagnostics.LaunchArgumentOutOfRange.Id, d.Id);
            Assert.Equal(DiagnosticSeverity.Error, d.Severity);
        });
    }

    // The words are those of the run-time check, so the build and the run say the same thing
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task LaunchArgument_Messages_NameTheKernelTheValueAndTheLimit()
    {
        var source = RoslynTestUtility.ReadTestCase(Cases);

        var messages = (await RunAsync(source, "Cpu")).Select(static d => d.GetMessage()).ToArray();

        Assert.Equal("The launch of 'Kernels.Fill' always fails: blockDimX is 2048; a block can have at most 1024 threads in x",
            messages[0]);
        Assert.Equal("The launch of 'Kernels.Fill' always fails: blockDimZ is 66; a block can have at most 64 threads in z",
            messages[1]);
        Assert.Equal("The launch of 'Kernels.Fill' always fails: gridDimY is 70000; a grid can have at most 65535 blocks in y",
            messages[2]);
        Assert.Equal("The launch of 'Kernels.Fill' always fails: gridDimX is 0; every launch dimension must be at least 1",
            messages[3]);
        Assert.Equal("The launch of 'Kernels.Fill' always fails: a block of 64 x 32 x 1 threads exceeds the 1024 threads per block of every GPU",
            messages[4]);
        Assert.Equal("The launch of 'Kernels.Fill' always fails: the block dimensions that are constants multiply to 2048, more than the 1024 threads per block of every GPU",
            messages[5]);
        Assert.Equal("The launch of 'Imported.Scale' always fails: blockDimZ is 67; a block can have at most 64 threads in z",
            messages[12]);
    }

    // The limits themselves, a block of 32 x 32, values that are read at run time, and arguments that are left out
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public async Task LaunchArgument_ValuesAtTheLimits_ReportNothingInAccepted(string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(Cases);
        var accepted = source.IndexOf("public static class Accepted", StringComparison.Ordinal);

        var diagnostics = await RunAsync(source, dialect);

        Assert.DoesNotContain(diagnostics, d => d.Location.SourceSpan.Start > accepted);
    }

    // The per-block shared memory of a launch: the strictest target GPU (dynamic plus the static bytes of the kernel on
    // the CUDA dialect, the dynamic bytes alone on the CPU paths), the largest target GPU, and PTX or an unknown
    // architecture, whose GPUs the table may not know
    [Theory]
    [Scenario(TestScenario.Boundary)]
    // The default targets (sm_86 SASS and compute_86 PTX): 99 KB less the 4 bytes of the epoch
    [InlineData("Cuda", null, "Fill", 101372, null)]
    [InlineData("Cuda", null, "Fill", 101373, "CURI0131")]
    [InlineData("Cuda", null, "Fill", 300000, "CURI0131")]
    [InlineData("Cuda", "compute_86,sm_86", "Fill", 101372, null)]
    // The epoch only warns: the CUDA compiler removes it from a module in which nothing reads it, and 101376 bytes launch
    [InlineData("Cuda", "compute_86,sm_86", "Fill", 101373, "CURI0131")]
    [InlineData("Cuda", "compute_86,sm_86", "Fill", 101376, "CURI0131")]
    [InlineData("Cuda", "compute_86,sm_86", "Fill", 101377, "CURI0130")]
    // 163 KB is the largest limit of sm_80 and sm_86
    [InlineData("Cuda", "compute_80,sm_80;compute_86,sm_86", "Fill", 166912, "CURI0131")]
    [InlineData("Cuda", "compute_80,sm_80;compute_86,sm_86", "Fill", 166913, "CURI0130")]
    [InlineData("Cuda", "compute_86,sm_86;compute_130,sm_130", "Fill", 300000, "CURI0131")]
    // Architecture-specific PTX runs on 9.0 alone, so no newer GPU can take more than its 227 KB; plain PTX may
    [InlineData("Cuda", "compute_90a,compute_90a", "Fill", 232449, "CURI0130")]
    [InlineData("Cuda", "compute_90,compute_90", "Fill", 232449, "CURI0131")]
    // 227 KB, and the oversized 327 KB of a kernel that allows it
    [InlineData("Cuda", "compute_107,sm_107", "Fill", 232444, null)]
    [InlineData("Cuda", "compute_107,sm_107", "Fill", 232448, "CURI0131")]
    [InlineData("Cuda", "compute_107,sm_107", "Fill", 232449, "CURI0130")]
    [InlineData("Cuda", "compute_107,sm_107", "Big", 300000, null)]
    [InlineData("Cuda", "compute_107,sm_107", "Big", 334844, null)]
    [InlineData("Cuda", "compute_107,sm_107", "Big", 334848, "CURI0131")]
    [InlineData("Cuda", "compute_107,sm_107", "Big", 334849, "CURI0130")]
    // 32 KB of static shared memory and the epoch of Staged are in the CUDA total, but they only warn: the CUDA compiler
    // may remove a declaration. The error needs the dynamic bytes alone to be above the limit
    [InlineData("Cuda", "compute_86,sm_86", "Staged", 68604, null)]
    [InlineData("Cuda", "compute_86,sm_86", "Staged", 68605, "CURI0131")]
    [InlineData("Cuda", "compute_86,sm_86", "Staged", 101376, "CURI0131")]
    [InlineData("Cuda", "compute_86,sm_86", "Staged", 101377, "CURI0130")]
    [InlineData("Cuda", null, "Staged", 68605, "CURI0131")]
    // The 4 bytes of the grid barrier only warn as well: the CUDA compiler removes a barrier it proves unreachable
    [InlineData("Cuda", "compute_86,sm_86", "Grid", 101368, null)]
    [InlineData("Cuda", "compute_86,sm_86", "Grid", 101369, "CURI0131")]
    [InlineData("Cuda", "compute_86,sm_86", "Grid", 101376, "CURI0131")]
    [InlineData("Cuda", "compute_86,sm_86", "Grid", 101377, "CURI0130")]
    // The CPU launch check counts the dynamic bytes alone, whatever PTX the fatbin carries
    [InlineData("Cpu", null, "Fill", 101376, null)]
    [InlineData("Cpu", null, "Fill", 101377, "CURI0130")]
    [InlineData("Cpu", null, "Fill", 300000, "CURI0130")]
    [InlineData("Cpu", "compute_86,sm_86", "Staged", 68605, null)]
    [InlineData("Cpu", "compute_130,sm_130", "Fill", 300000, null)]
    public async Task LaunchArgument_SharedMemory_ReportsByTheLimitsOfTheTargets(string dialect, string? architectures,
        string kernel, int bytes, string? expectedId)
    {
        var call = $"sharedMemBytes: {bytes}";
        var source = KernelSource + CallerSource(kernel, call);

        var diagnostics = await RunAsync(source, dialect, architectures);

        if (expectedId is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(expectedId, diagnostic.Id);
        Assert.Equal(Range(source, call), ToRange(diagnostic));
        Assert.Equal(expectedId == "CURI0130" ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning, diagnostic.Severity);
    }

    // The sizes in the warning: the total, its dynamic and static parts, and the strictest GPU
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task LaunchArgument_SharedMemoryAboveStrictestTarget_WarningNamesTheParts()
    {
        var source = KernelSource + CallerSource("Staged", "sharedMemBytes: 70000");

        var diagnostics = await RunAsync(source, "Cuda");

        Assert.Equal(
            "The launch of 'Kernels.Staged' requests 102772 bytes of shared memory per block (70000 dynamic plus 32772 static), " +
            "more than the 101376 bytes of the target GPU sm_86 (CuriusTargetArchitectures); that GPU rejects the launch " +
            "if the CUDA compiler keeps every static byte",
            Assert.Single(diagnostics).GetMessage());
    }

    // The error of a launch that no target has: the dynamic bytes and the largest limit. The static bytes are left out,
    // because they do not decide the error
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task LaunchArgument_SharedMemoryAboveEveryTarget_ErrorNamesTheLimit()
    {
        var source = KernelSource + CallerSource("Staged", "sharedMemBytes: 110000");

        var diagnostics = await RunAsync(source, "Cuda", "compute_86,sm_86");

        Assert.Equal(
            "The launch of 'Kernels.Staged' always fails: sharedMemBytes is 110000; no target GPU " +
            "(CuriusTargetArchitectures) allows more than 101376 bytes of shared memory per block",
            Assert.Single(diagnostics).GetMessage());
    }

    // A kernel whose own name ends in Ptr: LaunchBigPtr is its array launcher, so AllowOversizedSharedMemory of BigPtr
    // applies (327 KB on sm_107), and the message names BigPtr
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda", 334844, null)]
    [InlineData("Cuda", 334845, "CURI0131")]
    [InlineData("Cuda", 334849, "CURI0130")]
    [InlineData("Cpu", 334848, null)]
    [InlineData("Cpu", 334849, "CURI0130")]
    public async Task LaunchArgument_KernelNameEndingInPtr_UsesTheLimitsOfThatKernel(string dialect, int bytes,
        string? expectedId)
    {
        var source = $$"""
            using Kassyi.Curius.Core;

            public static partial class Kernels
            {
                [GpuKernel(AllowOversizedSharedMemory = true)]
                public static void BigPtr(int[] data)
                {
                    data[ThreadIndex.X] = 1;
                }
            }

            public static class Caller
            {
                public static void Run() =>
                    Kernels.LaunchBigPtr(new int[1], gridDimX: 1, blockDimX: 32, sharedMemBytes: {{bytes}});
            }
            """;

        var diagnostics = await RunAsync(source, dialect, "compute_107,sm_107");

        if (expectedId is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(expectedId, diagnostic.Id);
        Assert.Contains("'Kernels.BigPtr'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    // LaunchBigPtr is the pointer launcher of Big and the array launcher of BigPtr, which allow different amounts, so
    // neither limit is applied
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public async Task LaunchArgument_NameFittingTwoKernels_SharedMemoryIsNotJudged(string dialect)
    {
        const string source = """
            using Kassyi.Curius.Core;

            public static partial class Kernels
            {
                [GpuKernel]
                public static void Big(int[] data)
                {
                    data[ThreadIndex.X] = 1;
                }

                [GpuKernel(AllowOversizedSharedMemory = true)]
                public static void BigPtr(int[] data)
                {
                    data[ThreadIndex.X] = 1;
                }
            }

            public static class Caller
            {
                public static void Run() =>
                    Kernels.LaunchBigPtr(new int[1], gridDimX: 1, blockDimX: 32, sharedMemBytes: 300000);
            }
            """;

        Assert.Empty(await RunAsync(source, dialect, "compute_107,sm_107"));
    }

    // The launchers of a library carry the limits of the library's own targets, and BigPtr, which is private there, is
    // not visible to the caller, where LaunchBigPtr would look like the pointer launcher of Big. Only the dimensions are
    // judged
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda", "compute_86,sm_86")]
    [InlineData("Cpu", "compute_86,sm_86")]
    [InlineData("Cpu", null)]
    [InlineData("Cpu", "compute_107,sm_107")]
    public async Task LaunchArgument_KernelOfALibrary_SharedMemoryIsNotJudged(string dialect, string? architectures)
    {
        const string librarySource = """
            using Kassyi.Curius.Core;

            public static partial class LibKernels
            {
                [GpuKernel]
                public static void Big(int[] data)
                {
                    data[ThreadIndex.X] = 1;
                }

                [GpuKernel(AllowOversizedSharedMemory = true)]
                private static void BigPtr(int[] data)
                {
                    data[ThreadIndex.X] = 1;
                }
            }
            """;
        const string source = """
            public static class Caller
            {
                public static void Run()
                {
                    LibKernels.LaunchBig(new int[1], gridDimX: 1, blockDimX: 32, sharedMemBytes: 150000);
                    LibKernels.LaunchBigPtr(new int[1], gridDimX: 1, blockDimX: 32, sharedMemBytes: 300000);
                    LibKernels.LaunchBig(new int[1], gridDimX: 1, blockDimX: 2048, sharedMemBytes: 150000);
                }
            }
            """;
        var library = DeviceLibraryBuilder.Build("LaunchLib",
            new Dictionary<string, string> { [ArchitecturesKey] = "compute_107,sm_107" }, librarySource);
        var consumer = DeviceLibraryBuilder.CreateConsumer(source, library);
        Assert.Empty(consumer.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        var diagnostics = await AnalyzeAsync(consumer, dialect, CreateOptions(architectures));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("CURI0130", diagnostic.Id);
        Assert.Equal(Range(source, "blockDimX: 2048"), ToRange(diagnostic));
    }

    // A [CudaImport] launcher runs its own fatbin: the driver checks sharedMemBytes against the device, and the target
    // architectures of this project say nothing about it. Its dimensions are still checked
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "compute_86,sm_86")]
    [InlineData("Cuda", "compute_86,sm_86")]
    [InlineData("Cpu", null)]
    public async Task LaunchArgument_CudaImportSharedMemory_IsNotJudged(string dialect, string? architectures)
    {
        const string source = """
            using Kassyi.Curius.Core;
            using System.Runtime.InteropServices;

            public static partial class Imported
            {
                [CudaImport("k.fatbin")]
                public static partial void Scale([In] float[] data, uint blockDimX, uint sharedMemBytes);
            }

            public static class Caller
            {
                public static void Run()
                {
                    Imported.Scale(new float[1], blockDimX: 32, sharedMemBytes: 150000);
                    Imported.Scale(new float[1], blockDimX: 2048, sharedMemBytes: 150000);
                }
            }
            """;

        var diagnostics = await RunAsync(source, dialect, architectures);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("CURI0130", diagnostic.Id);
        Assert.Contains("blockDimX is 2048", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    // The shared memory of a launch that leaves sharedMemBytes out, or reads it at run time, is not judged
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("")]
    [InlineData("sharedMemBytes: bytes")]
    public async Task LaunchArgument_SharedMemoryNotConstant_ReportsNothing(string argument)
    {
        var source = KernelSource + CallerSource("Fill", argument, "uint bytes");

        var diagnostics = await RunAsync(source, "Cuda", "compute_86,sm_86");

        Assert.Empty(diagnostics);
    }

    // The limits of the build and of the run are one set of numbers
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void LaunchDimensionLimits_RunTimeCheck_RejectsExactlyWhatTheBuildReports()
    {
        uint[] maxima =
        [
            LaunchLimits.MaxGridDimX, LaunchLimits.MaxGridDimYZ, LaunchLimits.MaxGridDimYZ,
            LaunchLimits.MaxBlockDimXY, LaunchLimits.MaxBlockDimXY, LaunchLimits.MaxBlockDimZ
        ];
        Assert.Equal(LaunchLimits.MaxThreadsPerBlock, (uint)LaunchDimensionLimits.MaxThreadsPerBlock);

        for (var axis = 0; axis < LaunchDimensionLimits.Count; axis++)
        {
            Assert.Equal(maxima[axis], (uint)LaunchDimensionLimits.GetMax(axis));
            Assert.Null(LaunchDimensionLimits.Describe(axis, maxima[axis]));
            foreach (var value in new[] { 0L, maxima[axis] + 1L })
            {
                var dimensions = new uint[] { 1, 1, 1, 1, 1, 1 };
                dimensions[axis] = (uint)value;
                var exception = Assert.Throws<ArgumentOutOfRangeException>(() => LaunchLimits.CheckLaunch(
                    dimensions[0], dimensions[1], dimensions[2], dimensions[3], dimensions[4], dimensions[5], "K.Name"));
                Assert.Contains(LaunchDimensionLimits.Describe(axis, value)!, exception.Message, StringComparison.Ordinal);
            }
        }
    }

    // The grid of a cooperative kernel against the smallest GPU of the target architectures (CURI0135). It stays a
    // warning on the CPU dialect above the largest GPU too, where the CPU launch check throws: the launch may never
    // run, or the caller may expect the exception (#799)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    // The largest GPU of sm_121 (48 multiprocessors) holds 1152 blocks, the smallest one (40) 960; 6 multiprocessors
    // of sm_86 hold 96
    [InlineData("Cuda", null, "Grid", "gridDimX: 96", null, null)]
    [InlineData("Cuda", null, "Grid", "gridDimX: 97", "gridDimX: 97", "CURI0135")]
    [InlineData("Cuda", null, "Grid", "gridDimX: 100000", "gridDimX: 100000", "CURI0135")]
    [InlineData("Cpu", null, "Grid", "gridDimX: 96", null, null)]
    [InlineData("Cpu", null, "Grid", "gridDimX: 97", "gridDimX: 97", "CURI0135")]
    [InlineData("Cpu", null, "Grid", "gridDimX: 1152", "gridDimX: 1152", "CURI0135")]
    [InlineData("Cpu", null, "Grid", "gridDimX: 1153", "gridDimX: 1153", "CURI0135")]
    [InlineData("Cpu", "compute_86,sm_86", "Grid", "gridDimX: 1344", "gridDimX: 1344", "CURI0135")]
    [InlineData("Cpu", "compute_86,sm_86", "Grid", "gridDimX: 1345", "gridDimX: 1345", "CURI0135")]
    [InlineData("Cuda", "compute_121,sm_121", "Grid", "gridDimX: 960", null, null)]
    [InlineData("Cuda", "compute_121,sm_121", "Grid", "gridDimX: 961", "gridDimX: 961", "CURI0135")]
    // A block of 96 threads takes exactly 3 warps: 16 blocks on each of the 6 multiprocessors
    // mutant: CooperativeCapacity.cs:GetBlocksPerMultiprocessor `threadsPerBlock + WarpSize - 1` -> `+ WarpSize`
    [InlineData("Cuda", null, "Grid", "gridDimX: 96, blockDimX: 96", null, null)]
    [InlineData("Cuda", null, "Grid", "gridDimX: 97, blockDimX: 96", "gridDimX: 97", "CURI0135")]
    // A block of 97 threads takes 4 warps: 12 blocks on each of the 6 multiprocessors
    [InlineData("Cuda", null, "Grid", "gridDimX: 72, blockDimX: 97", null, null)]
    [InlineData("Cuda", null, "Grid", "gridDimX: 73, blockDimX: 97", "gridDimX: 73", "CURI0135")]
    // The blocks of all dimensions, reported at the largest one; the block size and the shared memory lower the
    // capacity
    [InlineData("Cuda", null, "Grid", "gridDimX: 7, gridDimY: 14", "gridDimY: 14", "CURI0135")]
    [InlineData("Cuda", null, "Grid", "gridDimX: 6, blockDimX: 1024", null, null)]
    [InlineData("Cuda", null, "Grid", "gridDimX: 7, blockDimX: 1024", "gridDimX: 7", "CURI0135")]
    [InlineData("Cuda", null, "Grid", "gridDimX: 13, sharedMemBytes: 40000", "gridDimX: 13", "CURI0135")]
    // A value read at run time is at least 1
    [InlineData("Cuda", null, "Grid", "gridDimX: n, blockDimX: 1024", null, null)]
    [InlineData("Cuda", null, "Grid", "gridDimX: 97, gridDimY: n", "gridDimX: 97", "CURI0135")]
    [InlineData("Cuda", null, "Grid", "gridDimX: 96, blockDimX: n, sharedMemBytes: n", null, null)]
    // More shared memory than a multiprocessor has is reported alone: no grid fits
    [InlineData("Cuda", null, "Grid", "gridDimX: 1, sharedMemBytes: 110000", "sharedMemBytes: 110000", "CURI0131")]
    [InlineData("Cpu", null, "Grid", "gridDimX: 1, sharedMemBytes: 110000", "sharedMemBytes: 110000", "CURI0130")]
    // No confirmed smallest GPU (the largest one decides), no known architecture, a kernel that is not cooperative
    [InlineData("Cuda", "compute_90,sm_90", "Grid", "gridDimX: 4608", null, null)]
    [InlineData("Cuda", "compute_90,sm_90", "Grid", "gridDimX: 4609", "gridDimX: 4609", "CURI0135")]
    [InlineData("Cpu", "compute_90,sm_90", "Grid", "gridDimX: 4608", null, null)]
    [InlineData("Cpu", "compute_90,sm_90", "Grid", "gridDimX: 4609", "gridDimX: 4609", "CURI0135")]
    [InlineData("Cpu", "compute_130,sm_130", "Grid", "gridDimX: 100000", null, null)]
    [InlineData("Cpu", null, "Fill", "gridDimX: 100000", null, null)]
    // A dimension that every GPU rejects is reported alone
    [InlineData("Cpu", null, "Grid", "gridDimX: 1153, gridDimY: 0", "gridDimY: 0", "CURI0130")]
    public async Task LaunchArgument_CooperativeGrid_ReportsByTheCapacityOfTheTargets(string dialect,
        string? architectures, string kernel, string arguments, string? reported, string? expectedId)
    {
        var source = KernelSource + $$"""

            public static class Caller
            {
                public static void Run(uint n) => Kernels.Launch{{kernel}}(new int[1], {{arguments}});
            }

            """;

        var diagnostics = await RunAsync(source, dialect, architectures);

        if (expectedId is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(expectedId, diagnostic.Id);
        Assert.Equal(Range(source, reported!), ToRange(diagnostic)); // An expected diagnostic names its argument
        var expectedSeverity = expectedId == "CURI0130" ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
        Assert.Equal(expectedSeverity, diagnostic.Severity);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("gridDimX: 1000",
        "The cooperative launch of 'Kernels.Grid' has at least 1000 blocks, but at most 96 fit at once on a target " +
        "GPU sm_86 with 6 multiprocessors (CuriusTargetArchitectures); that GPU rejects the launch")]
    [InlineData("gridDimX: 2000",
        "The cooperative launch of 'Kernels.Grid' has at least 2000 blocks, but at most 96 fit at once on a target " +
        "GPU sm_86 with 6 multiprocessors (CuriusTargetArchitectures); that GPU rejects the launch")]
    public async Task LaunchArgument_CooperativeGridMessages_NameTheBlocksAndTheGpu(string arguments, string expected)
    {
        var source = KernelSource + $$"""

            public static class Caller
            {
                public static void Run() => Kernels.LaunchGrid(new int[1], {{arguments}});
            }

            """;

        var diagnostic = Assert.Single(await RunAsync(source, "Cpu"));

        Assert.Equal(expected, diagnostic.GetMessage());
    }

    private static string CallerSource(string kernel, string argument, string parameters = "") =>
        $$"""

        public static class Caller
        {
            public static void Run({{(parameters.Length == 0 ? "" : parameters)}})
            {
                Kernels.Launch{{kernel}}({{(kernel == "Staged" ? "new float[1]" : "new int[1]")}}, gridDimX: 1, blockDimX: 32{{(argument.Length == 0 ? "" : ", " + argument)}});
            }
        }

        """;

    // Runs the generator, then the analyzer on the compilation with the launchers
    private static async Task<ImmutableArray<Diagnostic>> RunAsync(string source, string dialect,
        string? architectures = null)
    {
        var options = CreateOptions(architectures);
        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, dialect, options);
        return await AnalyzeAsync(output, dialect, options);
    }

    private static Dictionary<string, string>? CreateOptions(string? architectures) => architectures is null
        ? null
        : new Dictionary<string, string> { [ArchitecturesKey] = architectures };

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(Compilation compilation, string dialect,
        Dictionary<string, string>? options)
    {
        var analyzerOptions = new AnalyzerOptions(
            ImmutableArray<AdditionalText>.Empty,
            new TestAnalyzerConfigOptionsProvider(dialect, options));

        var diagnostics = await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new LaunchArgumentAnalyzer()), analyzerOptions)
            .GetAnalyzerDiagnosticsAsync();
        return diagnostics
            .Where(static d => d.Id is "CURI0130" or "CURI0131" or "CURI0135")
            .OrderBy(static d => d.Location.SourceSpan.Start)
            .ToImmutableArray();
    }

    private static (int StartLine, int StartColumn, int EndLine, int EndColumn) ToRange(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetLineSpan().Span;
        return (span.Start.Line + 1, span.Start.Character + 1, span.End.Line + 1, span.End.Character + 1);
    }

    // The range of the one place where the text occurs
    private static (int StartLine, int StartColumn, int EndLine, int EndColumn) Range(string source, string text)
    {
        var start = source.IndexOf(text, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{text}' is not in the source");
        Assert.Equal(start, source.LastIndexOf(text, StringComparison.Ordinal));
        var span = SourceText.From(source).Lines.GetLinePositionSpan(new TextSpan(start, text.Length));
        return (span.Start.Line + 1, span.Start.Character + 1, span.End.Line + 1, span.End.Character + 1);
    }
}
