namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>
/// Windows native toolchain that compiles with the LLVM <c>clang-cl.exe</c> on top of the Visual Studio environment
/// (<c>vswhere.exe</c> and <c>vcvarsall.bat</c>: the MSVC STL, the C runtime and the Windows SDK) and links with
/// <c>link.exe</c>. Selected with <c>CuriusNativeCompiler=ClangCl</c>.
/// </summary>
public sealed class ClangClToolchain : INativeToolchain
{
    /// <summary>The error code of "no usable clang-cl was found".</summary>
    public const string ClangClNotFoundErrorCode = "CURI5007";

    /// <summary>The warning code of "clang-cl needs Visual Studio, which was not found".</summary>
    public const string MsvcEnvironmentMissingWarningCode = "CURI5008";

    private const string X64 = "x64";

    // The static assertion of the MSVC STL (yvals_core.h) on the version of the compiler
    private const string StlRejectsCompilerCode = "STL1000";

    private readonly IProcessRunner _processRunner;
    private readonly MsvcEnvironmentResolver _environment;
    private readonly string? _clangClPathOverride;
    private readonly object _identitySync = new();
    private ClangClInstallation? _installation;
    private string? _version;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClangClToolchain"/> class.
    /// </summary>
    /// <param name="processRunner">The process runner used to invoke external processes.</param>
    /// <param name="instructionSet">The x86-64 level the module may assume.</param>
    /// <param name="clangClPathOverride">Optional path of <c>clang-cl.exe</c> (<c>CuriusClangClPath</c>); when set, it is the only place searched.</param>
    /// <param name="disableCache">If <see langword="true"/>, bypasses the static <c>vcvarsall.bat</c> environment cache.</param>
    /// <param name="vswherePathOverride">Optional explicit path to <c>vswhere.exe</c> (primarily for unit testing across OSes).</param>
    public ClangClToolchain(
        IProcessRunner processRunner,
        NativeInstructionSet instructionSet,
        string? clangClPathOverride = null,
        bool disableCache = false,
        string? vswherePathOverride = null)
    {
        _processRunner = processRunner;
        InstructionSet = instructionSet;
        _clangClPathOverride = clangClPathOverride;
        _environment = new MsvcEnvironmentResolver(processRunner, disableCache, vswherePathOverride);
    }

    /// <inheritdoc />
    public string Name => "clang-cl";

    /// <inheritdoc />
    public bool IsWindows => true;

    /// <summary>Gets the x86-64 level the module may assume.</summary>
    public NativeInstructionSet InstructionSet { get; }

    /// <inheritdoc />
    public IReadOnlyList<string> RuntimeLibraries =>
        _installation is { } installation ? [installation.OpenMpRuntimePath] : [];

    /// <inheritdoc />
    public ToolchainPreparationResult PrepareEnvironment(
        string[] architectures,
        TaskLoggingHelper log,
        CancellationToken cancellationToken = default)
    {
        foreach (var architecture in architectures)
        {
            if (!string.Equals(architecture, X64, StringComparison.Ordinal))
            {
                log.LogError(
                    $"CuriusNativeCompiler=ClangCl builds native CPU kernels for x64 only, not for {architecture}. " +
                    "Remove CuriusMultiTarget if it is set, or use CuriusNativeCompiler=Msvc.");
                return ToolchainPreparationResult.Failed;
            }
        }

        var env = _environment.GetVcvarsEnvironment(X64, cancellationToken);
        if (env is null)
        {
            log.LogWarning(
                subcategory: null, warningCode: MsvcEnvironmentMissingWarningCode, helpKeyword: null, file: null,
                lineNumber: 0, columnNumber: 0, endLineNumber: 0, endColumnNumber: 0,
                message: "clang-cl builds against the MSVC STL, C runtime and Windows SDK and links with link.exe, " +
                "but Visual Studio was not found (vswhere.exe / vcvarsall.bat). Install the Visual Studio Build " +
                "Tools with the 'Desktop development with C++' workload (component " +
                "Microsoft.VisualStudio.Component.VC.Tools.x86.x64): " +
                "https://visualstudio.microsoft.com/visual-cpp-build-tools/. Skipping native CPU kernel " +
                "compilation; execution will fall back to the managed C# runner.");
            return ToolchainPreparationResult.SkipCompilation;
        }

        var installation = ClangClLocator.Find(_clangClPathOverride, env, out var probed);
        if (installation is null)
        {
            log.LogError(
                subcategory: null, errorCode: ClangClNotFoundErrorCode, helpKeyword: null, file: null,
                lineNumber: 0, columnNumber: 0, endLineNumber: 0, endColumnNumber: 0,
                message: "CuriusNativeCompiler=ClangCl, but no usable clang-cl was found. " +
                $"Probed: {probed}. Install LLVM for Windows " +
                "(https://github.com/llvm/llvm-project/releases, or 'winget install LLVM.LLVM'), or set " +
                "CuriusClangClPath to clang-cl.exe. A usable install has bin\\clang-cl.exe, bin\\libomp.dll and " +
                "lib\\libomp.lib.");
            return ToolchainPreparationResult.Failed;
        }

        _environment.Remember(X64, env);
        _installation = installation;
        return ToolchainPreparationResult.Ready;
    }

    /// <inheritdoc />
    public Dictionary<string, string>? GetEnvironmentVariables(string architecture) =>
        _environment.GetEnvironment(MsvcEnvironmentResolver.ToVcvarsArchitecture(architecture));

    /// <inheritdoc />
    public CompilerIdentity GetCompilerIdentity(string architecture, CancellationToken cancellationToken = default)
    {
        var env = _environment.ResolveCompileEnvironment(
            MsvcEnvironmentResolver.ToVcvarsArchitecture(architecture), cancellationToken);
        var clangCl = RequireInstallation(env).ClangClPath;
        string version;
        lock (_identitySync)
        {
            version = _version ??= ReadVersion(clangCl, env, cancellationToken);
        }

        // clang-cl reads CL and _CL_ like cl.exe, INCLUDE and EXTERNAL_INCLUDE to find headers, CPATH and CPLUS_INCLUDE_PATH as
        // more include folders like clang++, and CCC_OVERRIDE_OPTIONS to rewrite flags
        return new CompilerIdentity(
            clangCl,
            version,
            NativeToolchainHelper.DescribeEnvironment(
                env, "CL", "_CL_", "INCLUDE", "EXTERNAL_INCLUDE", "CPATH", "CPLUS_INCLUDE_PATH",
                "CCC_OVERRIDE_OPTIONS"));
    }

    /// <inheritdoc />
    public string BuildCompileObjectArguments(
        string sourcePath,
        string objPath,
        string architecture,
        NativeSanitizers sanitizers = NativeSanitizers.None,
        string? pdbPath = null,
        bool runsOnNativeStacks = false)
    {
        // No stack-probe flag and no PDB: as with MSVC, the Windows __chkstk already probes large frames
        _ = pdbPath;
        _ = runsOnNativeStacks;
        if (sanitizers != NativeSanitizers.None)
        {
            throw new InvalidOperationException(
                "CuriusNativeSanitizers is not supported with CuriusNativeCompiler=ClangCl yet.");
        }

        return $"{CompileFlags}{NativeCompilerSettings.GetMarchFlag(InstructionSet)} " +
               $"\"{sourcePath}\" /Fo:\"{objPath}\"";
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
        NativeToolchainHelper.EnsureParentDirectory(objPath);
        var args = BuildCompileObjectArguments(
            sourcePath, objPath, architecture, sanitizers, pdbPath, runsOnNativeStacks);
        log.LogMessage(MessageImportance.Normal, $"Compiling C++ source for {architecture}: {sourcePath}");
        return TryRunClangCl("compile", args, architecture, sourcePath, objPath, log, cancellationToken);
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
        _ = runsOnNativeStacks;
        if (objPaths.Count == 0)
        {
            log.LogError("Cannot link native shared library with zero object files.");
            return false;
        }

        if (sanitizers != NativeSanitizers.None)
        {
            throw new InvalidOperationException(
                "CuriusNativeSanitizers is not supported with CuriusNativeCompiler=ClangCl yet.");
        }

        NativeToolchainHelper.EnsureParentDirectory(outputPath);
        var objs = NativeToolchainHelper.JoinQuotedPaths(objPaths);
        var linkOptions = string.Empty;
        if (InstructionSet != NativeInstructionSet.X8664)
        {
            var objectDirectory = Path.GetDirectoryName(objPaths[0]) ?? string.Empty;
            var guardObj = ClangClCpuGuard.EnsureObject(this, objectDirectory, InstructionSet, log, cancellationToken);
            if (guardObj is null)
            {
                return false;
            }

            objs += $" \"{guardObj}\"";
            linkOptions = " /link /ENTRY:__curius_dll_entry";
        }

        // link.exe, not lld-link (which the driver picks without a Visual Studio environment): the same tool and
        // defaults as the MSVC build, and nothing more to ship
        var args = $"{TargetFlags} /nologo /LD /openmp -fuse-ld=link {objs} /Fe:\"{outputPath}\"{linkOptions}";
        log.LogMessage(
            MessageImportance.Normal,
            $"Linking {objPaths.Count} C++ object(s) for {architecture}: {outputPath}");
        if (!TryRunClangCl("link", args, architecture, outputPath, outputPath, log, cancellationToken))
        {
            return false;
        }

        NativeToolchainHelper.CleanupWindowsLinkArtifacts(
            log, Path.GetDirectoryName(outputPath) ?? string.Empty, Path.GetFileNameWithoutExtension(outputPath));
        return true;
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

    /// <summary>
    /// Runs <c>clang-cl.exe</c> with <paramref name="arguments"/> in the Visual Studio environment and logs its
    /// warnings; succeeds when it exits with 0 and writes a non-empty <paramref name="expectedOutputPath"/>.
    /// <paramref name="step"/> names the step (compile, guard, link) in the error message.
    /// </summary>
    internal bool TryRunClangCl(
        string step,
        string arguments,
        string architecture,
        string warningContextFile,
        string expectedOutputPath,
        TaskLoggingHelper log,
        CancellationToken cancellationToken)
    {
        var env = _environment.ResolveCompileEnvironment(
            MsvcEnvironmentResolver.ToVcvarsArchitecture(architecture), cancellationToken);
        var startInfo = CreateStartInfo(RequireInstallation(env).ClangClPath, arguments, env);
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
                    $"clang-cl {step} exited with code 0 without producing a non-empty output '{expectedOutputPath}'.");
            }

            LogFailure(log, step, result);
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.LogError($"Failed to start clang-cl.exe. Details: {ex.Message}");
            return false;
        }
    }

    private ClangClInstallation RequireInstallation(Dictionary<string, string>? env)
    {
        if (_installation is { } known)
        {
            return known;
        }

        // Reached only by a caller that skipped PrepareEnvironment (the task always runs it first)
        var found = ClangClLocator.Find(_clangClPathOverride, env, out var probed) ??
                    throw new InvalidOperationException(
                        $"CuriusNativeCompiler=ClangCl, but no usable clang-cl was found. Probed: {probed}.");
        _installation = found;
        return found;
    }

    private string ReadVersion(string clangCl, Dictionary<string, string>? env, CancellationToken cancellationToken)
    {
        try
        {
            var result = _processRunner.Run(CreateStartInfo(clangCl, "--version", env), cancellationToken);
            return result.ExitCode == 0
                ? NativeToolchainHelper.ExtractFirstNonEmptyLine(result.StandardOutput)
                : "unknown";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            // The identity only keys the incremental record; a clang-cl that cannot start fails at the compile
            return "unknown (" + ex.Message + ")";
        }
    }

    private static ProcessStartInfo CreateStartInfo(string clangCl, string arguments, Dictionary<string, string>? env)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = clangCl,
            Arguments = arguments
        };

        if (env is not null)
        {
            foreach (var kvp in env)
            {
                startInfo.EnvironmentVariables[kvp.Key] = kvp.Value;
            }
        }

        return startInfo;
    }

    private static void LogFailure(TaskLoggingHelper log, string step, ProcessResult result)
    {
        // The MSVC STL rejects a Clang older than the one it was tested with: its own text names the version, but not that
        // LLVM is what has to be updated
        if (result.StandardOutput.Contains(StlRejectsCompilerCode) ||
            result.StandardError.Contains(StlRejectsCompilerCode))
        {
            log.LogError(
                subcategory: null, errorCode: ClangClNotFoundErrorCode, helpKeyword: null, file: null,
                lineNumber: 0, columnNumber: 0, endLineNumber: 0, endColumnNumber: 0,
                message: "CuriusNativeCompiler=ClangCl, but this clang-cl is too old for the installed Visual Studio: " +
                "its STL requires a newer Clang (error STL1000 below names the version). Update LLVM for Windows " +
                "(https://github.com/llvm/llvm-project/releases, or 'winget upgrade LLVM.LLVM'), or set " +
                "CuriusClangClPath to a newer clang-cl.exe.");
        }

        log.LogError($"clang-cl {step} failed with exit code {result.ExitCode}.");
        if (!string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            log.LogError(result.StandardOutput);
        }

        if (!string.IsNullOrWhiteSpace(result.StandardError))
        {
            log.LogError(result.StandardError);
        }

        RenamedIdentifierLogger.LogRenamedIdentifiers(log, result.StandardOutput, result.StandardError);
    }

    // Every clang-cl command starts with these flags, so that neither the LLVM installation nor its configuration file
    // chooses the target:
    // - --no-default-config: clang-cl.cfg can change any flag, and its content is not part of the compile record
    // - --target names x64 on an LLVM that targets another architecture by default, -m64 also after an -m32 in CL
    internal const string TargetFlags = "--no-default-config --target=x86_64-pc-windows-msvc -m64";

    // Each flag and why (clang-cl maps the MSVC spelling; checked with clang-cl -###):
    // - /O2 is -O3 in clang-cl
    // - /clang:-ffp-contract=off keeps one rounding per C++ operation as MSVC does (clang-cl contracts a*b+c into an
    //   FMA by default, and the bare -ffp-contract=off is ignored by clang-cl)
    // - /clang:-fno-strict-aliasing as the GCC / Clang build
    // - /clang:-fno-finite-loops keeps a loop that never ends, which C# defines: C++ lets clang assume that a loop
    //   without I/O, volatile or atomic accesses ends, and delete it. The cost: a loop whose wrapping counter may never
    //   pass its limit (i <= n, i += 2) may not be vectorized or unrolled; how much depends on the clang version
    // - /clang:-Werror=microsoft-goto replaces /we4533 (clang-cl drops it): a goto over an initialization is an error
    // - the four -Wno- flags silence the warnings of C# written forms the transpiler copies faithfully (a braced
    //   scalar, an unused expression value, a bool switch, C# operator precedence without parentheses)
    private const string CompileFlags =
        TargetFlags + " /c /nologo /std:c++17 /O2 /openmp /EHs /bigobj " +
        "/clang:-ffp-contract=off /clang:-fno-strict-aliasing /clang:-fno-finite-loops " +
        "/clang:-Werror=microsoft-goto " +
        "/clang:-Wno-braced-scalar-init /clang:-Wno-unused-value /clang:-Wno-switch-bool /clang:-Wno-parentheses";
}
