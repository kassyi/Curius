#nullable enable
using System.Text.RegularExpressions;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>
/// The driver functions that refuse to run during a global or thread-local capture are called only through
/// <c>RelaxedDriverCalls</c>, and every function of the driver binding is classified, so that a new one is judged
/// before it is used.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
public partial class RelaxedDriverCallSiteTests
{
    // Refused while a stream captures in global mode (or thread-local mode, on the capturing thread): 900, and for a
    // context of cuCtxCreate an access violation of the driver. Measured, except the three last ones (not used by
    // Curius; they are refused on the same grounds).
    private static readonly string[] s_refused =
    [
        "cuMemAlloc_v2", "cuMemFree_v2", "cuMemAllocAsync", "cuMemFreeAsync", "cuMemHostAlloc", "cuMemFreeHost",
        "cuEventQuery", "cuEventSynchronize", "cuStreamQuery", "cuStreamSynchronize", "cuCtxSynchronize",
        "cuGraphInstantiate", "cuGraphExecDestroy", "cuModuleUnload",
        "cuMemHostRegister", "cuMemAllocHost", "cuMemAllocManaged"
    ];

    // Measured to run during such a capture
    private static readonly string[] s_allowed =
    [
        "cuEventCreate", "cuEventDestroy_v2", "cuEventRecord", "cuEventElapsedTime",
        "cuStreamCreate", "cuStreamDestroy", "cuStreamGetCtx", "cuStreamIsCapturing", "cuStreamWaitEvent",
        "cuStreamBeginCapture", "cuStreamEndCapture", "cuThreadExchangeStreamCaptureMode", "cuLaunchHostFunc",
        "cuMemcpyDtoD_v2", "cuMemcpyDtoDAsync_v2", "cuMemcpyHtoDAsync_v2", "cuMemcpyDtoHAsync_v2",
        "cuModuleLoadDataEx", "cuMemsetD8Async", "cuMemsetD32Async", "cuMemGetInfo_v2",
        "cuMemHostGetDevicePointer",
        "cuModuleGetFunction", "cuModuleGetGlobal_v2", "cuLaunchKernel",
        "cuOccupancyMaxActiveBlocksPerMultiprocessor", "cuCtxCreate_v2", "cuCtxDestroy_v2",
        "cuDevicePrimaryCtxRetain", "cuGraphLaunch", "cuGraphDestroy"
    ];

    // Not measured during a capture: set-up and query functions that Curius calls outside a capture, and the functions
    // it does not use. The synchronous copies and the memset on the legacy stream (cuMemcpyHtoD_v2, cuMemcpyDtoH_v2,
    // cuMemsetD8_v2) are not made relaxed: while a blocking stream captures they fail with
    // CudaErrorStreamCaptureImplicit, in relaxed mode too (measured for cuMemsetD8_v2)
    private static readonly string[] s_unmeasured =
    [
        "cuInit", "cuDriverGetVersion", "cuDeviceGet", "cuDeviceGetAttribute", "cuDeviceGetName", "cuDeviceTotalMem",
        "cuDeviceCanAccessPeer", "cuCtxGetDevice", "cuCtxGetId", "cuCtxPushCurrent_v2", "cuCtxPopCurrent_v2",
        "cuCtxSetCurrent", "cuCtxGetCurrent", "cuCtxEnablePeerAccess", "cuCtxDisablePeerAccess",
        "cuDevicePrimaryCtxRelease_v2", "cuDevicePrimaryCtxReset_v2",
        "cuMemcpyHtoD_v2", "cuMemcpyDtoH_v2", "cuMemsetD8_v2",
        "cuLaunchCooperativeKernel", "cuStreamWaitValue32_v2", "cuStreamWriteValue32_v2", "cuGraphGetNodes",
        "cuFuncGetAttribute", "cuFuncGetModule", "cuFuncSetAttribute", "cuOccupancyMaxPotentialBlockSize",
        "cuMemHostUnregister", "cuMemRangeGetAttribute", "cuArrayCreate", "cuArrayDestroy", "cuTexObjectCreate",
        "cuTexObjectDestroy", "cuSurfObjectCreate", "cuSurfObjectDestroy"
    ];

    // The two entries of the user that wait for a stream: they check the stream in managed code and are the driver call
    // otherwise (a wait of the user is not made relaxed)
    private static readonly string[] s_userWaitFiles = ["CudaStream.cs", "CudaEventTimer.cs"];

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void RefusedDriverFunctions_AreCalledOnlyThroughRelaxedDriverCalls()
    {
        // mutant: KernelMemoryHandler.cs ReadWord `RelaxedDriverCalls.StreamSynchronize(stream)` back to
        // `CudaDriverApi.cuStreamSynchronize(stream)`
        var call = CallPattern();
        var violations = new List<string>();
        foreach (var file in SourceFiles())
        {
            var name = Path.GetFileName(file);
            if (name == "RelaxedDriverCalls.cs" || s_userWaitFiles.Contains(name))
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var match = call.Match(lines[i]);
                if (match.Success && !lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal))
                {
                    violations.Add($"{Path.GetRelativePath(RepositoryPaths.Root, file)}:{i + 1}: {match.Value}");
                }
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RefusedDriverFunctions_AreFoundInTheSourcesOfTheUserWaits()
    {
        // The two files that are skipped by the scan above really do call a refused function: the scan sees such a call
        var call = CallPattern();
        foreach (var name in s_userWaitFiles)
        {
            var file = SourceFiles().Single(path => Path.GetFileName(path) == name);
            Assert.Matches(call, File.ReadAllText(file));
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void EveryDriverFunction_IsClassified()
    {
        // A function that is added to the binding is refused, allowed or unmeasured only once someone has decided
        var yaml = File.ReadAllText(RepositoryPaths.Combine("src", "NativeApi", "cuda_driver_api.yml"));
        var declared = NamePattern().Matches(yaml).Select(static match => match.Groups[1].Value).ToHashSet();
        var classified = s_refused.Concat(s_allowed).Concat(s_unmeasured).ToArray();

        Assert.NotEmpty(declared);
        var twice = classified.GroupBy(static name => name).Where(static group => group.Count() > 1);
        Assert.Empty(twice.Select(static group => group.Key));
        Assert.Empty(declared.Except(classified).Order());
        Assert.Empty(classified.Except(declared).Order());
    }

    private static string[] SourceFiles() =>
        new[] { "Runtime", "Stdlib" }
            .SelectMany(static folder => Directory.GetFiles(
                RepositoryPaths.Combine("src", folder), "*.cs", SearchOption.AllDirectories))
            .Where(static path => !IsBuildOutput(path))
            .Order()
            .ToArray();

    private static bool IsBuildOutput(string path)
    {
        var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Contains("obj") || parts.Contains("bin");
    }

    private static Regex CallPattern() =>
        new(@"CudaDriverApi\.(" + string.Join("|", s_refused) + @")\b", RegexOptions.CultureInvariant);

    [GeneratedRegex(@"^  - name:\s+(\w+)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
