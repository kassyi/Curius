using Kassyi.Curius.Generated;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>
/// Dynamic shared memory above the default 48 KB per block on the CUDA path (#545): the launch's <c>sharedMemBytes</c>
/// opts the function in (<c>cuFuncSetAttribute(MAX_DYNAMIC_SHARED_SIZE_BYTES)</c>) once, and a request above the
/// device's opt-in limit (static plus dynamic) is an <see cref="ArgumentOutOfRangeException"/> before the launch.
/// </summary>
/// <remarks>
/// Properties: (1) every request with static + dynamic &lt;= the opt-in limit launches and the kernel sees the whole
/// region (the sums match the host); (2) every request above it throws, naming the kernel, the bytes and the limit,
/// and launches nothing; (3) the opt-in happens at most once per function and only for a request above the default.
/// The limits are read from the device, so the boundaries hold on any GPU.
/// </remarks>
[Collection(TestCollections.DeviceExclusive)]
public class DynamicSharedMemoryLimitTests : TranspilerTestBase
{
    private const int BlockSize = 256;
    private const uint DefaultLimitBytes = 48 * 1024;
    private const int StaticElements = 1024;
    private const string KernelPrefix = "__curius_k_Kassyi__Curius__Tests__Cuda__DynamicSharedMemoryLimitKernels__";

    private delegate void Launcher(uint[] output, int n, uint sharedMemBytes);

    private static readonly Launcher s_fillAndSum = static (output, n, bytes) =>
        DynamicSharedMemoryLimitKernels.LaunchFillAndSumKernel(output, n, blockDimX: BlockSize, sharedMemBytes: bytes);

    private static readonly Launcher s_staticPlusDynamic = static (output, n, bytes) =>
        DynamicSharedMemoryLimitKernels.LaunchStaticPlusDynamicKernel(output, n, blockDimX: BlockSize,
            sharedMemBytes: bytes);

    private static uint ElementValue(int i) => (uint)i * 2654435761u + 12345u;

    // The sums of FillAndSumKernel (staticElements = 0) or StaticPlusDynamicKernel for n dynamic elements
    private static uint[] ExpectedSums(int n, int staticElements)
    {
        var expected = new uint[BlockSize];
        for (var t = 0; t < BlockSize; t++)
        {
            uint sum = 0;
            for (var j = t; j < staticElements; j += BlockSize)
            {
                sum += ElementValue(staticElements - 1 - j);
            }

            for (var j = t; j < n; j += BlockSize)
            {
                sum += ElementValue(n - 1 - j);
            }

            expected[t] = sum;
        }

        return expected;
    }

    private static IntPtr GetFunction(string kernel)
    {
        var module = CuriusModuleContext_Kassyi_x00002eCurius_x00002eTests_x00002eCuda.GetOrLoadModule();
        return GpuKernelLoader.GetFunction(module, KernelPrefix + kernel);
    }

    private static int FunctionAttribute(IntPtr hfunc, CuFunctionAttribute attribute)
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuFuncGetAttribute(out var value, attribute, hfunc));
        return value;
    }

    private static int DeviceAttribute(CudaDriverApi.CuDeviceAttribute attribute)
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetDevice(out var device));
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGetAttribute(out var value, attribute, device));
        return value;
    }

    private static int OptInLimit => DeviceAttribute(CudaDriverApi.CuDeviceAttribute.MaxSharedMemoryPerBlockOptin);

    private static int StaticBytes(string kernel) =>
        FunctionAttribute(GetFunction(kernel), CuFunctionAttribute.SharedSizeBytes);

    private static void AssertLaunchSums(Launcher launch, uint bytes, int staticElements)
    {
        var n = (int)(bytes / 4);
        var output = new uint[BlockSize];
        launch(output, n, bytes);
        Assert.Equal(ExpectedSums(n, staticElements), output);
    }

    private static void SkipIfOptInNotAboveDefault() =>
        Skip.If(OptInLimit <= DefaultLimitBytes, "The GPU allows no shared memory above 48 KB per block.");

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void Launch_DynamicSharedMemoryAtDefault48KbLimit_ProducesExpectedSumsWithoutOptIn()
    {
        var bytes = DefaultLimitBytes - (uint)StaticBytes(nameof(DynamicSharedMemoryLimitKernels.DefaultLimitKernel));
        var n = (int)(bytes / 4);
        var output = new uint[BlockSize];
        DynamicSharedMemoryLimitKernels.LaunchDefaultLimitKernel(output, n, blockDimX: BlockSize, sharedMemBytes: bytes);

        Assert.Equal(ExpectedSums(n, 0), output);
        var hfunc = GetFunction(nameof(DynamicSharedMemoryLimitKernels.DefaultLimitKernel));
        Assert.Equal(0, DynamicSharedMemoryOptIn.GetOptInCount(hfunc));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void Launch_DynamicSharedMemoryAt48KbPlusOneByte_ProducesExpectedSums()
    {
        SkipIfOptInNotAboveDefault();

        // n * 4 = 48 KB, one byte of the request is unused
        const uint bytes = DefaultLimitBytes + 1;
        var output = new uint[BlockSize];
        s_fillAndSum(output, (int)(DefaultLimitBytes / 4), bytes);
        Assert.Equal(ExpectedSums((int)(DefaultLimitBytes / 4), 0), output);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_DynamicSharedMemoryAt64Kb_UsesWholeRegionAndMatchesExpectedSums()
    {
        SkipIfOptInNotAboveDefault();
        AssertLaunchSums(s_fillAndSum, 64 * 1024, 0);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void Launch_DynamicSharedMemoryAtOptInLimit_ProducesExpectedSums()
    {
        SkipIfOptInNotAboveDefault();
        var bytes = (uint)(OptInLimit - StaticBytes(nameof(DynamicSharedMemoryLimitKernels.FillAndSumKernel)));
        AssertLaunchSums(s_fillAndSum, bytes, 0);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void Launch_StaticPlusDynamicAtOptInLimit_ProducesExpectedSums()
    {
        SkipIfOptInNotAboveDefault();
        var staticBytes = StaticBytes(nameof(DynamicSharedMemoryLimitKernels.StaticPlusDynamicKernel));
        Assert.True(staticBytes >= StaticElements * sizeof(uint), $"static shared memory is {staticBytes} bytes");

        AssertLaunchSums(s_staticPlusDynamic, (uint)(OptInLimit - staticBytes), StaticElements);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void Launch_DynamicSharedMemoryAboveOptInLimit_ThrowsBeforeLaunching()
    {
        var limit = OptInLimit;
        var staticBytes = StaticBytes(nameof(DynamicSharedMemoryLimitKernels.FillAndSumKernel));
        var bytes = (uint)(limit - staticBytes + 1);
        var output = new uint[BlockSize];

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => s_fillAndSum(output, (int)(bytes / 4), bytes));

        Assert.Equal("sharedMemBytes", ex.ParamName);
        Assert.StartsWith(
            $"Curius: sharedMemBytes {bytes} plus {staticBytes} bytes of static shared memory exceeds the {limit} bytes of " +
            $"shared memory per block of this GPU (sm_{DeviceComputeCapability()}); the GPU rejects the launch with " +
            "CUDA_ERROR_INVALID_VALUE (DynamicSharedMemoryLimitKernels.FillAndSumKernel).", ex.Message);
        Assert.All(output, static value => Assert.Equal(0u, value));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void Launch_StaticPlusDynamicAboveOptInLimit_ThrowsNamingStaticBytes()
    {
        SkipIfOptInNotAboveDefault();
        var limit = OptInLimit;
        var staticBytes = StaticBytes(nameof(DynamicSharedMemoryLimitKernels.StaticPlusDynamicKernel));
        var bytes = (uint)(limit - staticBytes + 1);
        var output = new uint[BlockSize];

        // The dynamic part alone is below the limit
        Assert.True(bytes < limit);
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => s_staticPlusDynamic(output, (int)(bytes / 4), bytes));

        Assert.Equal("sharedMemBytes", ex.ParamName);
        Assert.Contains($"plus {staticBytes} bytes of static shared memory exceeds the {limit} bytes", ex.Message);
        Assert.Contains("(DynamicSharedMemoryLimitKernels.StaticPlusDynamicKernel)", ex.Message);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void Launch_DynamicSharedMemoryAtMaxValue_ThrowsWithoutOverflow()
    {
        var output = new uint[BlockSize];
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            DynamicSharedMemoryLimitKernels.LaunchFillAndSumKernel(output, 1, blockDimX: BlockSize,
                sharedMemBytes: uint.MaxValue));
        Assert.Contains($"sharedMemBytes {uint.MaxValue} plus", ex.Message);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    public void Launch_RepeatedRequestsAboveDefaultLimit_OptsInOnlyOnce()
    {
        SkipIfOptInNotAboveDefault();
        var hfunc = GetFunction(nameof(DynamicSharedMemoryLimitKernels.FillAndSumKernel));
        var staticBytes = FunctionAttribute(hfunc, CuFunctionAttribute.SharedSizeBytes);

        for (var i = 0; i < 3; i++)
        {
            AssertLaunchSums(s_fillAndSum, 64 * 1024, 0);
            AssertLaunchSums(s_fillAndSum, 1024, 0);
            AssertLaunchSums(s_fillAndSum, 80 * 1024, 0);
        }

        // Any other test of this kernel opts in at most once as well
        Assert.Equal(1, DynamicSharedMemoryOptIn.GetOptInCount(hfunc));
        Assert.Equal(OptInLimit - staticBytes,
            FunctionAttribute(hfunc, CuFunctionAttribute.MaxDynamicSharedSizeBytes));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void Launch_OptedInKernelThenSmallLaunch_PreservesOccupancy()
    {
        SkipIfOptInNotAboveDefault();
        var hfunc = GetFunction(nameof(DynamicSharedMemoryLimitKernels.OccupancyKernel));
        Assert.Equal(0, DynamicSharedMemoryOptIn.GetOptInCount(hfunc));
        var before = Occupancy(hfunc, 1024);

        var output = new uint[BlockSize];
        DynamicSharedMemoryLimitKernels.LaunchOccupancyKernel(output, 64 * 1024 / 4, blockDimX: BlockSize,
            sharedMemBytes: 64 * 1024);
        Assert.Equal(ExpectedSums(64 * 1024 / 4, 0), output);
        Assert.Equal(1, DynamicSharedMemoryOptIn.GetOptInCount(hfunc));

        Assert.Equal(before, Occupancy(hfunc, 1024));
    }

    // The result of the query of device attribute 150 and its value; the value is meaningful only on success
    private static (CUresult Result, int Value) QueryOversizedLimit()
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetDevice(out var device));
        var result = CudaDriverApi.cuDeviceGetAttribute(out var value,
            CudaDriverApi.CuDeviceAttribute.MaxOversizedSharedMemoryPerBlock, device);
        return (result, value);
    }

    private static bool DeviceHasOversizedSharedMemory()
    {
        var (result, value) = QueryOversizedLimit();
        return result == CUresult.CudaSuccess && value > OptInLimit;
    }

    private static void PrepareAllowingOversized(IntPtr hfunc, uint bytes)
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        DynamicSharedMemoryOptIn.Prepare(hfunc, bytes, "DynamicSharedMemoryLimitKernels.FillAndSumKernel",
            allowsOversizedSharedMemory: true);
    }

    // A GPU without an oversized configuration answers the query with its opt-in limit, not with an error or 0 (seen on
    // an RTX 3070 Ti with driver 621.24), so only a value above the opt-in limit means an oversized configuration
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void OversizedLimitQuery_ComputeCapability86_ReturnsTheOptInLimit()
    {
        Skip.If(DeviceComputeCapability() != "86", "The recorded answer is that of a compute capability 8.6 GPU.");

        var (result, value) = QueryOversizedLimit();

        Assert.Equal(CUresult.CudaSuccess, result);
        Assert.Equal(OptInLimit, value);
    }

    // On a GPU without an oversized shared memory configuration, a kernel that allows it opts in and is rejected at the
    // same bytes as one that does not, and never sets the shared memory mode
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.Boundary)]
    public void PrepareAllowingOversized_WithoutOversizedConfiguration_BehavesAsUnmarked()
    {
        SkipIfOptInNotAboveDefault();
        Skip.If(DeviceHasOversizedSharedMemory(), "The GPU has an oversized shared memory configuration.");
        var hfunc = GetFunction(nameof(DynamicSharedMemoryLimitKernels.FillAndSumKernel));
        var maxBytes = (uint)(OptInLimit - StaticBytes(nameof(DynamicSharedMemoryLimitKernels.FillAndSumKernel)));

        foreach (var bytes in new[] { DefaultLimitBytes + 1, maxBytes })
        {
            PrepareAllowingOversized(hfunc, bytes);
            AssertLaunchSums(s_fillAndSum, bytes, 0);
        }

        var output = new uint[BlockSize];
        var marked = Assert.Throws<ArgumentOutOfRangeException>(() => PrepareAllowingOversized(hfunc, maxBytes + 1));
        var unmarked = Assert.Throws<ArgumentOutOfRangeException>(() =>
            s_fillAndSum(output, (int)((maxBytes + 1) / 4), maxBytes + 1));

        Assert.Equal(unmarked.ParamName, marked.ParamName);
        Assert.Equal(unmarked.Message, marked.Message);
        Assert.DoesNotContain("AllowOversizedSharedMemory", marked.Message);
        Assert.Equal(1, DynamicSharedMemoryOptIn.GetOptInCount(hfunc));
        Assert.Equal(0, DynamicSharedMemoryOptIn.GetModeSetCount(hfunc));
    }

    private static int Occupancy(IntPtr hfunc, nuint dynamicBytes)
    {
        using var scope = new GpuKernelLoader.CudaContextScope();
        CudaException.ThrowIfError(
            CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(out var blocks, hfunc, BlockSize, dynamicBytes));
        return blocks;
    }

    private static string DeviceComputeCapability() =>
        $"{DeviceAttribute(CudaDriverApi.CuDeviceAttribute.ComputeCapabilityMajor)}" +
        $"{DeviceAttribute(CudaDriverApi.CuDeviceAttribute.ComputeCapabilityMinor)}";
}
