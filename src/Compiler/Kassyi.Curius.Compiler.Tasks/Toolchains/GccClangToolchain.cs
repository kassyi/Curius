namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>
/// POSIX / Linux native toolchain implementation using <c>g++</c> or <c>clang++</c> to build shared libraries.
/// </summary>
public sealed class GccClangToolchain : INativeToolchain
{
    private static readonly string[] s_defaultCandidates = ["g++", "clang++", "c++"];

    private readonly IProcessRunner _processRunner;
    private readonly string[] _compilerCandidates;
    private readonly string _hostArchitecture;
    private readonly bool _freestanding;
    private readonly object _compilerResolutionLock = new();
    private string? _resolvedCompiler;
    private string? _resolvedVersion;

    /// <summary>
    /// Initializes a new instance of the <see cref="GccClangToolchain"/> class.
    /// </summary>
    /// <param name="processRunner">The process runner used to invoke external processes.</param>
    /// <param name="compilerExecutable">Optional explicit compiler executable name or path (defaults to probing <c>CXX</c>, <c>g++</c>, <c>clang++</c>).</param>
    /// <param name="hostArchitecture">
    /// The architecture (<c>x64</c> or <c>arm64</c>) the compiler builds for; defaults to the architecture of the build
    /// process.
    /// </param>
    /// <param name="freestanding">
    /// Builds a module with no C runtime, no C++ runtime and no OpenMP: <c>-ffreestanding -nostdlib</c>, as one shared
    /// object that only imports what the module itself names.
    /// </param>
    public GccClangToolchain(IProcessRunner processRunner, string? compilerExecutable = null,
        string? hostArchitecture = null, bool freestanding = false)
    {
        _processRunner = processRunner;
        _freestanding = freestanding;
        _hostArchitecture = hostArchitecture ?? CompileCppToNativeTask.HostArchitecture;
        if (compilerExecutable is { Length: > 0 } && !string.IsNullOrWhiteSpace(compilerExecutable))
        {
            _compilerCandidates = [compilerExecutable];
        }
        else
        {
            var cxxEnv = Environment.GetEnvironmentVariable("CXX");
            _compilerCandidates = cxxEnv is { Length: > 0 } && !string.IsNullOrWhiteSpace(cxxEnv)
                ? [cxxEnv, .. s_defaultCandidates]
                : s_defaultCandidates;
        }
    }

    /// <inheritdoc />
    public string Name => "GCC/Clang";

    /// <inheritdoc />
    public bool IsWindows => false;

    /// <inheritdoc />
    public IReadOnlyList<string> RuntimeLibraries => [];

    /// <inheritdoc />
    public ToolchainPreparationResult PrepareEnvironment(
        string[] architectures,
        TaskLoggingHelper log,
        CancellationToken cancellationToken = default)
    {
        // The compiler is invoked without a target option, so it builds for the host only. A library for another
        // architecture would be a host image under that architecture's name, which fails only when it is loaded.
        foreach (var architecture in architectures)
        {
            if (!string.Equals(architecture, _hostArchitecture, StringComparison.Ordinal))
            {
                log.LogError(
                    $"The GCC/Clang toolchain cannot build native CPU kernels for {architecture}: it builds only for " +
                    $"the host architecture ({_hostArchitecture}) and does not cross-compile. " +
                    $"Remove CuriusMultiTarget, or build on an {architecture} machine.");
                return ToolchainPreparationResult.Failed;
            }
        }

        foreach (var candidate in _compilerCandidates)
        {
            if (TryProbeCompiler(candidate, cancellationToken, out var version))
            {
                _resolvedCompiler = candidate;
                _resolvedVersion = version;
                return ToolchainPreparationResult.Ready;
            }
        }

        var probed = string.Join(", ", _compilerCandidates);
        log.LogWarning(
            $"C++ compiler was not found (probed: {probed}). Skipping native CPU kernel compilation; execution will fall back to the managed C# runner. Install g++ or clang++ (with OpenMP support) to enable native CPU AOT compilation.");
        return ToolchainPreparationResult.SkipCompilation;
    }

    /// <inheritdoc />
    public Dictionary<string, string>? GetEnvironmentVariables(string architecture) => null;

    /// <inheritdoc />
    public CompilerIdentity GetCompilerIdentity(
        string architecture,
        CancellationToken cancellationToken = default)
    {
        var (compiler, version) = ResolveCompilerAndVersion(cancellationToken);
        var resolvedPath = NativeToolchainHelper.FindExecutableInPath(compiler, env: null);
        // Read by the compiler from the environment the build runs in: the C++ include paths, the options Clang adds
        // to its command line, and the folders GCC takes its compiler passes and assembler from
        return new CompilerIdentity(resolvedPath, version,
            NativeToolchainHelper.DescribeEnvironment(null,
                "CPATH", "CPLUS_INCLUDE_PATH", "CCC_OVERRIDE_OPTIONS", "GCC_EXEC_PREFIX", "COMPILER_PATH"));
    }

    // [WHY] GCC at -O2 inlines a recursive function into itself, three levels of a 60 KiB frame into one of 176 KiB: one
    // step of the recursion is then larger than the margin of __curius_ensure_stack (ErrorChannel.hpp), and the next call
    // runs past the end of the stack before its check. 0 stops inlining that would make a large frame larger. A bound
    // above 0 is not enough: GCC applies it to one inlining at a time, and with 50 a cycle of three functions still
    // became a frame two and a half times the largest of them. Frames under 256 bytes (large-stack-frame) are still
    // inlined, so a small recursion keeps its speed, which noinline would take. GCC ignores the parameter for a function
    // marked always_inline ([GpuInline] or AggressiveInlining)
    private const string GccFrameGrowthFlag = " --param=large-stack-frame-growth=0";

    // [WHY] -fno-finite-loops: C++ lets the compiler assume that a loop without I/O, volatile or atomic accesses ends,
    // even when it writes memory. C# defines an endless loop and a kernel may contain one, so C# wins (semantics
    // charter). At -O2 both g++ and clang++ delete such a loop, or everything that leads to it. The option is
    // documented from GCC 10 and Clang 12; an older compiler stops the build on an unknown option, so it is left out
    // there (AcceptsNoFiniteLoops). The cost: clang may no longer vectorize or unroll a loop whose wrapping counter may
    // never pass its limit (i <= n, i += 2); Clang 18 does not vectorize i <= n, Clang 23 does behind a run-time check
    private const string NoFiniteLoopsFlag = " -fno-finite-loops";

    // [WHY] -fno-strict-aliasing: C# reads one memory through views of different element types (MemoryMarshal.Cast,
    // an [In] Memory<short> and ArraySegment<int> of one array), and the generated code reaches it through pointers of
    // those types; -O2 would let gcc and clang assume they never overlap and read a value from before a write. MSVC
    // never makes that assumption
    /// <inheritdoc />
    public string BuildCompileObjectArguments(
        string sourcePath,
        string objPath,
        string architecture,
        NativeSanitizers sanitizers = NativeSanitizers.None,
        string? pdbPath = null,
        bool runsOnNativeStacks = false)
    {
        if (_freestanding)
        {
            return BuildFreestandingCompileArguments(sourcePath, objPath);
        }

        var stackClashFlag = runsOnNativeStacks ? " -fstack-clash-protection" : "";
        // Clang has no such parameter (it warns about it). It does not inline a function into itself, but it does inline
        // the functions of a longer cycle into one frame, so the documented limit counts them together
        var version = ResolveCompilerAndVersion(CancellationToken.None).Version;
        var frameGrowthFlag = GccClangVersion.IsClang(version) ? "" : GccFrameGrowthFlag;
        var finiteLoopsFlag = GccClangVersion.AcceptsNoFiniteLoops(version) ? NoFiniteLoopsFlag : "";
        return "-c -O2 -fno-strict-aliasing -fPIC -std=c++17 -fopenmp -Wno-unused-label" +
               $"{finiteLoopsFlag}{frameGrowthFlag}{stackClashFlag}{BuildSanitizerFlags(sanitizers)} " +
               $"\"{sourcePath}\" -o \"{objPath}\"";
    }

    // [WHY] -ffreestanding: the compiler assumes no library function (the module defines memset and memcpy itself).
    // -fno-stack-protector and -fno-exceptions: the cookie check and the unwinder live in the runtime. No -fopenmp.
    private string BuildFreestandingCompileArguments(string sourcePath, string objPath)
    {
        var version = ResolveCompilerAndVersion(CancellationToken.None).Version;
        var finiteLoopsFlag = GccClangVersion.AcceptsNoFiniteLoops(version) ? NoFiniteLoopsFlag : "";
        return "-c -O2 -fno-strict-aliasing -fPIC -std=c++17 -ffreestanding -fno-stack-protector -fno-exceptions " +
               $"-fno-rtti{finiteLoopsFlag} \"{sourcePath}\" -o \"{objPath}\"";
    }

    /// <inheritdoc />
    public bool TryCompileToObject(
        string sourcePath,
        string objPath,
        string architecture,
        TaskLoggingHelper log,
        CancellationToken cancellationToken = default,
        NativeSanitizers sanitizers = NativeSanitizers.None,
        string? pdbPath = null,
        bool runsOnNativeStacks = false)
    {
        var (compiler, _) = ResolveCompilerAndVersion(cancellationToken);
        NativeToolchainHelper.EnsureParentDirectory(objPath);
        var args = BuildCompileObjectArguments(
            sourcePath, objPath, architecture, sanitizers, pdbPath, runsOnNativeStacks);

        log.LogMessage(
            MessageImportance.Normal,
            $"Compiling C++ source for {architecture} with {compiler}: {sourcePath}");

        return TryRunCompiler(compiler, args, sourcePath, objPath, log, cancellationToken);
    }

    /// <inheritdoc />
    public bool TryLinkSharedLibrary(
        IReadOnlyList<string> objPaths,
        string outputPath,
        string architecture,
        TaskLoggingHelper log,
        CancellationToken cancellationToken = default,
        NativeSanitizers sanitizers = NativeSanitizers.None,
        bool runsOnNativeStacks = false)
    {
        if (objPaths.Count == 0)
        {
            log.LogError("Cannot link native shared library with zero object files.");
            return false;
        }

        var (compiler, _) = ResolveCompilerAndVersion(cancellationToken);
        NativeToolchainHelper.EnsureParentDirectory(outputPath);

        var joinedObjs = NativeToolchainHelper.JoinQuotedPaths(objPaths);
        // Keep the shared library mapped after dlopen/NativeLibrary.Free so an installed SIGSEGV handler is never unmapped.
        var nodeleteFlag = runsOnNativeStacks ? " -Wl,-z,nodelete" : "";
        // [WHY] --no-undefined: -shared accepts an undefined symbol, which only dlopen would report, and the caller
        // then falls back to its managed route without a word. A freestanding module must define everything it calls.
        var args = _freestanding
            ? $"-shared -ffreestanding -nostdlib -fPIC -Wl,--no-undefined {joinedObjs} -o \"{outputPath}\""
            : $"-shared -fopenmp{nodeleteFlag}{BuildSanitizerFlags(sanitizers)} {joinedObjs} -o \"{outputPath}\"";

        log.LogMessage(
            MessageImportance.Normal,
            $"Linking {objPaths.Count} C++ object(s) for {architecture} with {compiler}: {outputPath}");

        return TryRunCompiler(compiler, args, outputPath, outputPath, log, cancellationToken);
    }

    /// <inheritdoc />
    public bool TryCompileCppToSharedLibrary(
        string sourcePath,
        string outputPath,
        string architecture,
        TaskLoggingHelper log,
        CancellationToken cancellationToken = default,
        NativeSanitizers sanitizers = NativeSanitizers.None,
        bool runsOnNativeStacks = false) =>
        NativeToolchainHelper.TryCompileSingleSourceToSharedLibrary(
            this, sourcePath, outputPath, architecture, log, cancellationToken, sanitizers, runsOnNativeStacks);

    private bool TryRunCompiler(
        string compiler,
        string args,
        string warningContextFile,
        string expectedOutputPath,
        TaskLoggingHelper log,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = compiler,
            Arguments = args
        };

        try
        {
            var result = _processRunner.Run(startInfo, cancellationToken);

            if (result.ExitCode == 0 && NativeToolchainHelper.HasNonEmptyFile(expectedOutputPath))
            {
                NvccOutputParser.LogCompilerWarnings(
                    log, warningContextFile, result.StandardOutput, result.StandardError);
                return true;
            }

            if (result.ExitCode == 0)
            {
                log.LogError(
                    $"{compiler} exited with code 0 without producing a non-empty output '{expectedOutputPath}'.");
            }

            log.LogError($"{compiler} compilation failed with exit code {result.ExitCode}.");
            if (!string.IsNullOrWhiteSpace(result.StandardOutput))
            {
                log.LogMessage(MessageImportance.High, result.StandardOutput);
            }

            if (!string.IsNullOrWhiteSpace(result.StandardError))
            {
                log.LogError(result.StandardError);
            }

            RenamedIdentifierLogger.LogRenamedIdentifiers(log, result.StandardOutput, result.StandardError);
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.LogError($"Failed to start {compiler}. Ensure a C++ compiler is installed. Details: {ex.Message}");
            return false;
        }
    }

    // " -fsanitize=<names> [-fno-sanitize-recover=undefined] -fno-omit-frame-pointer -g", or "" when disabled.
    // -fno-sanitize-recover=undefined stops at the first UBSan report; -fno-omit-frame-pointer and -g give readable stacks.
    private static string BuildSanitizerFlags(NativeSanitizers sanitizers)
    {
        var hasAddress = (sanitizers & NativeSanitizers.Address) != 0;
        var hasUndefined = (sanitizers & NativeSanitizers.Undefined) != 0;
        if (!hasAddress && !hasUndefined)
        {
            return "";
        }

        var names = (hasAddress, hasUndefined) switch
        {
            (true, true) => "address,undefined",
            (true, false) => "address",
            (false, true) => "undefined",
            _ => ""
        };
        var recover = hasUndefined ? " -fno-sanitize-recover=undefined" : "";
        return $" -fsanitize={names}{recover} -fno-omit-frame-pointer -g";
    }

    private (string Compiler, string Version) ResolveCompilerAndVersion(CancellationToken cancellationToken)
    {
        lock (_compilerResolutionLock)
        {
            if (_resolvedCompiler is not null)
            {
                return (_resolvedCompiler, _resolvedVersion ?? "unknown");
            }

            foreach (var candidate in _compilerCandidates)
            {
                if (TryProbeCompiler(candidate, cancellationToken, out var version))
                {
                    _resolvedCompiler = candidate;
                    _resolvedVersion = version;
                    return (candidate, version);
                }
            }

            return (_compilerCandidates[0], "unknown");
        }
    }

    private bool TryProbeCompiler(string executable, CancellationToken cancellationToken, out string version)
    {
        version = "unknown";
        try
        {
            var checkInfo = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = "--version"
            };
            var result = _processRunner.Run(checkInfo, cancellationToken);
            if (result.ExitCode != 0)
            {
                return false;
            }

            version = NativeToolchainHelper.ExtractFirstNonEmptyLine(result.StandardOutput);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}
