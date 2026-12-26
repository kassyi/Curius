#nullable enable
using Kassyi.Curius.Compiler.NativeApi;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

/// <summary>
/// The driver functions that refuse to run during a global or thread-local capture are called only through
/// <c>RelaxedDriverCalls</c>, also by the launchers that the compiler generates, and every function of the driver
/// binding is classified, so that a new one is judged before it is used.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class RelaxedDriverCallSiteTests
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
        "cuModuleGetFunction", "cuModuleGetGlobal_v2", "cuLaunchKernel", "cuLaunchCooperativeKernel",
        "cuOccupancyMaxActiveBlocksPerMultiprocessor", "cuCtxCreate_v2", "cuCtxDestroy_v2",
        "cuDevicePrimaryCtxRetain", "cuGraphLaunch", "cuGraphDestroy", "cuGraphGetNodes",
        "cuStreamGetCaptureInfo", "cuStreamUpdateCaptureDependencies", "cuGraphAddChildGraphNode"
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
        "cuStreamWaitValue32_v2", "cuStreamWriteValue32_v2",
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
        var violations = new List<string>();
        foreach (var file in SourceFiles())
        {
            var name = Path.GetFileName(file);
            if (name == "RelaxedDriverCalls.cs" || s_userWaitFiles.Contains(name))
            {
                continue;
            }

            foreach (var (line, function) in RefusedCalls(File.ReadAllText(file)))
            {
                violations.Add($"{Path.GetRelativePath(RepositoryPaths.Root, file)}:{line}: {function}");
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RefusedDriverFunctions_AreFoundInTheSourcesOfTheUserWaits()
    {
        // The two files that are skipped by the scan above really do call a refused function: the scan sees such a call
        foreach (var name in s_userWaitFiles)
        {
            var file = SourceFiles().Single(path => Path.GetFileName(path) == name);
            Assert.NotEmpty(RefusedCalls(File.ReadAllText(file)));
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Compiler_WritesNoRefusedDriverFunction()
    {
        // The launchers that the compiler generates call LaunchDriverCalls of the runtime instead: no text that the
        // compiler can write names a refused function.
        // mutant: ModuleKernelLaunchEmitter.cs:EmitLaunchSynchronization writes
        // `{HostTypeNames.CudaDriverApi}.cuCtxSynchronize()`
        var texts = 0;
        var violations = new List<string>();
        var folder = RepositoryPaths.Combine("src", "Compiler", "Kassyi.Curius.Compiler");
        foreach (var file in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
            {
                continue;
            }

            foreach (var (line, text) in WrittenTexts(File.ReadAllText(file)))
            {
                texts++;
                foreach (var function in s_refused)
                {
                    if (text.Contains(function, StringComparison.Ordinal))
                    {
                        violations.Add($"{Path.GetRelativePath(RepositoryPaths.Root, file)}:{line}: {function}");
                    }
                }
            }
        }

        Assert.True(texts > 1000, $"The scan found only {texts} texts.");
        Assert.Empty(violations);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void WrittenTexts_LiteralsAndInterpolatedTexts_AreFoundAndCommentsAreNot()
    {
        const string Source = """
            class C
            {
                // "a comment"
                string M(string x) => "literal" + $"before {x} after";
            }
            """;

        Assert.Equal([(4, "literal"), (4, "before "), (4, " after")], WrittenTexts(Source));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RefusedCalls_CallSplitOverLines_IsFoundAtItsLine()
    {
        // A call whose receiver and member are on different lines, a qualified receiver and a call in a comment or a
        // string: only the two real calls count.
        // mutant: RefusedCalls reads the source line by line instead of through the syntax tree
        const string Source = """
            class C
            {
                void M()
                {
                    // CudaDriverApi.cuMemAlloc_v2(out p, 8);
                    var text = "CudaDriverApi.cuMemFree_v2";
                    CudaDriverApi
                        .cuMemAlloc_v2(out var p, 8);
                    Kassyi.Curius.Runtime.Interop.CudaDriverApi.cuStreamSynchronize(s);
                    CudaDriverApi.cuEventCreate(out var e, 0);
                }
            }
            """;

        Assert.Equal([(8, "cuMemAlloc_v2"), (9, "cuStreamSynchronize")], RefusedCalls(Source));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void EveryDriverFunction_IsClassified()
    {
        // A function that is added to the binding is refused, allowed or unmeasured only once someone has decided
        var yaml = File.ReadAllText(RepositoryPaths.Combine("src", "NativeApi", "cuda_driver_api.yml"));
        if (!NativeApiYamlReader.TryRead(yaml, out var definition, out var readError))
        {
            Assert.Fail("cuda_driver_api.yml does not read: " + readError);
        }

        var declared = definition.Methods.Select(static method => method.Name).ToHashSet();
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
        // Below the repository only: a clone may lie in a folder named bin
        var parts = Path.GetRelativePath(RepositoryPaths.Root, path)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Contains("obj") || parts.Contains("bin");
    }

    // The string literals and the text parts of the interpolated strings
    private static List<(int Line, string Text)> WrittenTexts(string source)
    {
        var found = new List<(int Line, string Text)>();
#pragma warning disable RS0030 // Parses source files of src/ that are outside the compilation of this test project
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
#pragma warning restore RS0030
        foreach (var node in root.DescendantNodes())
        {
            var token = node switch
            {
                LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) => literal.Token,
                InterpolatedStringTextSyntax text => text.TextToken,
                _ => default
            };
            if (token != default)
            {
                found.Add((token.GetLocation().GetLineSpan().StartLinePosition.Line + 1, token.ValueText));
            }
        }

        return found;
    }

    // The calls of a refused function of the driver binding, as (line, function): a member access whose receiver ends in
    // the name CudaDriverApi, found in the syntax tree, so a split call counts and a comment or a string does not
    private static List<(int Line, string Function)> RefusedCalls(string source)
    {
        var found = new List<(int Line, string Function)>();
#pragma warning disable RS0030 // Parses source files of src/ that are outside the compilation of this test project
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
#pragma warning restore RS0030
        foreach (var access in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            var receiver = access.Expression switch
            {
                IdentifierNameSyntax identifier => identifier.Identifier.Text,
                MemberAccessExpressionSyntax qualified => qualified.Name.Identifier.Text,
                _ => string.Empty
            };
            var function = access.Name.Identifier.Text;
            if (receiver == "CudaDriverApi" && s_refused.Contains(function))
            {
                found.Add((access.Name.GetLocation().GetLineSpan().StartLinePosition.Line + 1, function));
            }
        }

        return found;
    }
}
