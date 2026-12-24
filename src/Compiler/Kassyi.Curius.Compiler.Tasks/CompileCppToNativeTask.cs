using System.Runtime.InteropServices;

namespace Kassyi.Curius.Compiler.Tasks;

/// <summary>
/// MSBuild task that compiles C++ host shadow translation units into object files in parallel and links each
/// native module into a platform dynamic-link library (.dll) via the configured <see cref="INativeToolchain"/>.
/// </summary>
public class CompileCppToNativeTask : CompileKernelTaskBase
{
    /// <summary>The extension appended to an object file path for its incremental build command record.</summary>
    public const string CommandRecordExtension = CppObjectCommandRecord.FileExtension;

    /// <summary>Gets or sets the C++ source files to compile.</summary>
    [Required]
    public ITaskItem[] CppSources { get; set; } = [];

    /// <summary>
    /// Gets or sets the root directory where per-architecture native object files, command records, and per-unit
    /// PDBs are written. Defaults to <c>objs</c> under <see cref="CompileKernelTaskBase.OutputDirectory"/> when unset.
    /// </summary>
    public string ObjectDirectory { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the native sanitizers to enable when compiling host C++ kernels (e.g., <c>address;undefined</c>,
    /// <c>address</c>, or <c>undefined</c>). Empty leaves sanitizers disabled.
    /// </summary>
    public string CuriusNativeSanitizers { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the native barrier model (<c>StateMachine</c> or <c>Stack</c>), checked for a valid value only. The
    /// flags that native stacks need (stack-clash probing on the compile and <c>-Wl,-z,nodelete</c> on the link of
    /// GCC/Clang) follow each module's native stacks line, which the generator decides
    /// (<see cref="Cpu.NativeStacksLine"/>), not this property.
    /// </summary>
    public string CuriusNativeBarrierModel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the compiler of the native CPU module on Windows: <c>Msvc</c> (default, also when empty) or
    /// <c>ClangCl</c>. Linux ignores it (a <c>ClangCl</c> value there logs warning CURI5009).
    /// </summary>
    public string CuriusNativeCompiler { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the x86-64 level the native module may assume: <c>x86-64</c>, <c>x86-64-v3</c> or
    /// <c>x86-64-v4</c>. Empty means <c>x86-64</c> for MSVC and <c>x86-64-v3</c> for clang-cl. Windows only.
    /// </summary>
    public string CuriusNativeInstructionSet { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full path of <c>clang-cl.exe</c>; when set it is the only place searched. Read only with
    /// <c>CuriusNativeCompiler=ClangCl</c>.
    /// </summary>
    public string CuriusClangClPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether to build a module with no C runtime and no system header: clang with
    /// <c>-ffreestanding</c> and no Visual Studio environment (<c>lld-link</c> of the same LLVM on Windows),
    /// <c>-ffreestanding -nostdlib</c> on GCC and Clang. The source defines everything it uses. On Windows it needs
    /// <c>CuriusNativeCompiler=ClangCl</c>; sanitizers are not supported. It applies to the toolchain the task creates
    /// itself, not to one that was set.
    /// </summary>
    public bool Freestanding
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets a value indicating whether a missing clang-cl is warning CURI5010 and skips the compilation, where
    /// it is error CURI5007 otherwise. A compile or link error stays an error. It applies to the toolchain the task
    /// creates itself, and only to <c>CuriusNativeCompiler=ClangCl</c>: the GCC / Clang toolchain already warns.
    /// </summary>
    public bool MissingCompilerIsWarning
    {
        get; set;
    }

    /// <summary>Gets or sets a value indicating whether to compile for multiple architectures (x64, arm64).</summary>
    public bool CuriusMultiTarget
    {
        get; set;
    }

    /// <summary>Gets or sets the resulting compiled native DLL task items.</summary>
    [Output]
    public ITaskItem[] OutputDlls { get; set; } = [];

    /// <summary>
    /// Gets or sets the runtime DLLs of the toolchain (the OpenMP runtime of clang-cl), as paths into its installation.
    /// The targets copy them next to the native modules; empty for MSVC.
    /// </summary>
    [Output]
    public ITaskItem[] OutputRuntimeLibraries { get; set; } = [];

    /// <summary>Gets or sets the per-unit intermediate object, command record, and PDB task items.</summary>
    [Output]
    public ITaskItem[] OutputIntermediateFiles { get; set; } = [];

    private string[] _architectures = [];
    private NativeSanitizers _sanitizers;
    private NativeCompilerKind _compiler;
    private NativeInstructionSet _instructionSet;
    private bool _skipCompilation;

    /// <inheritdoc />
    protected override ITaskItem[] GetSources() => CppSources;

    /// <inheritdoc />
    protected override void SetOutputItems(ITaskItem[] outputItems) => OutputDlls = outputItems;

    /// <inheritdoc />
    protected override ITaskItem[]? ProcessSourceItem(ITaskItem sourceItem) =>
        throw new NotSupportedException("CompileCppToNativeTask uses ExecuteCore for grouped module compilation.");

    /// <inheritdoc />
    protected override INativeToolchain CreateDefaultToolchain() =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && _compiler == NativeCompilerKind.ClangCl
            ? new ClangClToolchain(
                ProcessRunner,
                _instructionSet,
                string.IsNullOrWhiteSpace(CuriusClangClPath) ? null : CuriusClangClPath,
                DisableVcvarsCache,
                freestanding: Freestanding,
                missingCompilerIsWarning: MissingCompilerIsWarning)
            : !RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && Freestanding
                ? new GccClangToolchain(ProcessRunner, freestanding: true)
                : base.CreateDefaultToolchain();

    /// <inheritdoc />
    protected override bool OnBeforeExecute()
    {
        _architectures = GetTargetArchitectures();

        if (!TryReadNativeCompilerSettings())
        {
            return false;
        }

        if (!NativeSanitizerParser.TryParse(CuriusNativeSanitizers, out _sanitizers, out var invalidToken))
        {
            Log.LogError(
                $"Unknown CuriusNativeSanitizers value '{invalidToken}' in '{CuriusNativeSanitizers}'. " +
                "Supported values are 'address' and 'undefined' (separated by ';' or ','), or empty to disable " +
                "sanitizers.");
            return false;
        }

        if (_sanitizers != NativeSanitizers.None && (_compiler == NativeCompilerKind.ClangCl ||
                                                     Toolchain is ClangClToolchain))
        {
            Log.LogError(
                "CuriusNativeSanitizers is not supported with CuriusNativeCompiler=ClangCl yet. Build the " +
                "sanitized variant with CuriusNativeCompiler=Msvc.");
            return false;
        }

        if ((_sanitizers & NativeSanitizers.Undefined) != 0 && Toolchain is MsvcToolchain)
        {
            Log.LogWarning(MsvcToolchain.UndefinedSanitizerUnsupportedWarning);
        }

        var trimmedModel = (CuriusNativeBarrierModel ?? string.Empty).AsSpan().Trim();
        if (!trimmedModel.IsEmpty &&
            !trimmedModel.Equals("StateMachine".AsSpan(), StringComparison.OrdinalIgnoreCase) &&
            !trimmedModel.Equals("Stack".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            Log.LogError(
                $"CuriusNativeBarrierModel value '{CuriusNativeBarrierModel}' is invalid. " +
                "Supported values are 'StateMachine' and 'Stack'.");
            return false;
        }

        if (MockCompilation)
        {
            return true;
        }

        var prepResult = Toolchain.PrepareEnvironment(_architectures, Log, CancellationToken);
        if (prepResult == ToolchainPreparationResult.SkipCompilation)
        {
            _skipCompilation = true;
            return true;
        }

        return prepResult == ToolchainPreparationResult.Ready;
    }

    /// <inheritdoc />
    protected override bool ExecuteCore()
    {
        CancellationToken.ThrowIfCancellationRequested();

        var sources = GetSources();
        if (sources.Length == 0)
        {
            SetOutputItems([]);
            OutputIntermediateFiles = [];
            return true;
        }

        if (!Directory.Exists(OutputDirectory))
        {
            Directory.CreateDirectory(OutputDirectory);
        }

        if (!OnBeforeExecute())
        {
            return false;
        }

        if (_skipCompilation)
        {
            SetOutputItems([]);
            OutputIntermediateFiles = [];
            OutputRuntimeLibraries = [];
            return true;
        }

        var pathComparer = Toolchain.IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var modules = NativeModuleGrouper.Group(sources, pathComparer, Log);
        if (modules is null)
        {
            return false;
        }

        if (MockCompilation)
        {
            return ExecuteMockCompilation(modules);
        }

        return ExecuteNativeCompilationAndLink(modules, pathComparer);
    }

    // Reads CuriusNativeCompiler and CuriusNativeInstructionSet (the combination table of the spec). A task that was
    // given a toolchain directly ignores the properties, except that a ClangClToolchain decides the compiler kind.
    private bool TryReadNativeCompilerSettings()
    {
        // Before the checks that depend on the operating system, so that every OS gives this message
        if (Freestanding && NativeSanitizerParser.TryParse(CuriusNativeSanitizers, out var requested, out _) &&
            requested != NativeSanitizers.None)
        {
            Log.LogError(
                "Freestanding is not supported with CuriusNativeSanitizers: a sanitizer needs its runtime library.");
            return false;
        }

        if (!NativeCompilerSettings.TryParseCompiler(CuriusNativeCompiler, out _compiler))
        {
            Log.LogError(
                $"CuriusNativeCompiler value '{CuriusNativeCompiler}' is invalid. " +
                "Supported values are 'Msvc' and 'ClangCl'.");
            return false;
        }

        if (!NativeCompilerSettings.TryParseInstructionSet(CuriusNativeInstructionSet, _compiler, out _instructionSet))
        {
            Log.LogError(
                $"CuriusNativeInstructionSet value '{CuriusNativeInstructionSet}' is invalid. " +
                "Supported values are 'x86-64', 'x86-64-v3' and 'x86-64-v4'.");
            return false;
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            if (_compiler == NativeCompilerKind.ClangCl)
            {
                Log.LogWarning(
                    subcategory: null, warningCode: "CURI5009", helpKeyword: null, file: null, lineNumber: 0,
                    columnNumber: 0, endLineNumber: 0, endColumnNumber: 0,
                    message: "CuriusNativeCompiler=ClangCl applies to Windows only; this build uses the GCC/Clang " +
                    "toolchain. Put the property under Condition=\"'$(OS)' == 'Windows_NT'\".");
            }

            // This build uses the GCC / Clang toolchain, whatever the property says
            _compiler = NativeCompilerKind.Msvc;

            return true;
        }

        if (_compiler == NativeCompilerKind.Msvc && _instructionSet != NativeInstructionSet.X8664)
        {
            Log.LogError(
                $"CuriusNativeInstructionSet '{NativeCompilerSettings.GetLevelName(_instructionSet)}' needs " +
                "CuriusNativeCompiler=ClangCl; MSVC builds the native module for x86-64.");
            return false;
        }

        if (Freestanding && _compiler != NativeCompilerKind.ClangCl)
        {
            Log.LogError(
                "Freestanding builds the native module with clang-cl on Windows. Set CuriusNativeCompiler=ClangCl, " +
                "or leave Freestanding off.");
            return false;
        }

        if (Freestanding && _instructionSet != NativeInstructionSet.X8664)
        {
            // A module that checks the CPU itself must not have the compiler use newer instructions in its other code
            Log.LogError(
                "Freestanding builds the native module for x86-64 only. Set CuriusNativeInstructionSet=x86-64 " +
                "(an empty value means x86-64-v3 for clang-cl), and put the newer instructions behind a CPU check.");
            return false;
        }

        if (_compiler == NativeCompilerKind.ClangCl && CuriusMultiTarget)
        {
            Log.LogError(
                "CuriusNativeCompiler=ClangCl builds native CPU kernels for x64 only. Remove CuriusMultiTarget, " +
                "or use CuriusNativeCompiler=Msvc.");
            return false;
        }

        return true;
    }

    private bool ExecuteMockCompilation(NativeModuleGroup[] modules)
    {
        var dllItems = new ITaskItem[modules.Length * _architectures.Length];
        var index = 0;

        foreach (var module in modules)
        {
            foreach (var arch in _architectures)
            {
                var outputDllPath = Path.Combine(OutputDirectory, $"{module.ModuleStem}_{arch}.dll");
                File.WriteAllText(outputDllPath, "Mock Native DLL Content");
                dllItems[index++] = CreateDllOutputItem(outputDllPath);
            }
        }

        SetOutputItems(dllItems);
        OutputIntermediateFiles = [];
        return true;
    }

    private bool ExecuteNativeCompilationAndLink(NativeModuleGroup[] modules, StringComparer pathComparer)
    {
        var settings = new NativeUnitBuildSettings(
            string.IsNullOrWhiteSpace(ObjectDirectory) ? Path.Combine(OutputDirectory, "objs") : ObjectDirectory,
            OutputDirectory,
            Toolchain.IsWindows ? ".obj" : ".o",
            Toolchain.IsWindows && (_sanitizers & NativeSanitizers.Address) != 0,
            _sanitizers,
            pathComparer);
        var plan = NativeUnitBuildPlanner.Plan(modules, _architectures, settings, Toolchain, Log, CancellationToken);
        if (plan is null)
        {
            return false;
        }

        var intermediateBag = new ConcurrentBag<ITaskItem>();
        foreach (var artifacts in plan.UpToDateUnits)
        {
            AddIntermediateItems(intermediateBag, artifacts);
        }

        if (!CompilePendingUnits(plan, intermediateBag))
        {
            return false;
        }

        if (!LinkAndSignModules(plan.LinkTargets, intermediateBag))
        {
            return false;
        }

        OutputRuntimeLibraries = CreateRuntimeLibraryItems(Toolchain.RuntimeLibraries);
        return true;
    }

    // [WHY] The files of the toolchain itself, not copies in the output folder of each project: publish rejects two
    // files with one target path (NETSDK1152), and two kernel projects built with one LLVM name the same file only
    // this way. They are not signed: the OS loader reads them, not the Curius signature check.
    private static ITaskItem[] CreateRuntimeLibraryItems(IReadOnlyList<string> libraries)
    {
        var items = new ITaskItem[libraries.Count];
        for (var i = 0; i < libraries.Count; i++)
        {
            items[i] = new TaskItem(libraries[i]);
        }

        return items;
    }

    private bool CompilePendingUnits(NativeUnitBuildPlan plan, ConcurrentBag<ITaskItem> intermediateBag)
    {
        var pendingCount = plan.PendingUnits.Length;
        var skippedCount = plan.UpToDateUnits.Length;
        if (pendingCount == 0)
        {
            Log.LogMessage(
                MessageImportance.High,
                $"Skipping C++ object compilation: all {skippedCount} translation unit(s) are up-to-date.");
            return true;
        }

        var engine9 = BuildEngine as IBuildEngine9;
        var grantedCores = 0;
        var hasErrors = 0;

        try
        {
            var maxConcurrency = 1;
            if (engine9 is not null)
            {
                grantedCores = engine9.RequestCores(pendingCount);
                maxConcurrency = Math.Max(1, grantedCores);
            }

            Log.LogMessage(
                MessageImportance.High,
                $"Compiling {pendingCount} C++ translation unit(s) ({skippedCount} up-to-date) using " +
                $"{maxConcurrency} core(s) (IBuildEngine9={engine9 is not null}, granted={grantedCores}).");

            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = maxConcurrency,
                CancellationToken = CancellationToken
            };

            Parallel.ForEach(plan.PendingUnits, options, work =>
            {
                if (Volatile.Read(ref hasErrors) != 0)
                {
                    return;
                }

                if (!CompileUnit(work, intermediateBag))
                {
                    Interlocked.Exchange(ref hasErrors, 1);
                }
            });
        }
        finally
        {
            if (engine9 is not null && grantedCores > 0)
            {
                engine9.ReleaseCores(grantedCores);
            }
        }

        return Volatile.Read(ref hasErrors) == 0;
    }

    private bool CompileUnit(NativeUnitCompileWork work, ConcurrentBag<ITaskItem> intermediateBag)
    {
        CancellationToken.ThrowIfCancellationRequested();

        var artifacts = work.Artifacts;
        if (!CommandRecordFile.TryDelete(Log, artifacts.RecordPath, CppObjectCommandRecord.RecordDescription))
        {
            return false;
        }

        var sw = Stopwatch.StartNew();
        if (!Toolchain.TryCompileToObject(
                work.SourcePath,
                artifacts.ObjPath,
                work.Arch,
                work.RunsOnNativeStacks,
                Log,
                CancellationToken,
                _sanitizers,
                artifacts.VcPdbPath))
        {
            return false;
        }

        sw.Stop();
        if (!CommandRecordFile.TryWrite(
                Log, artifacts.RecordPath, work.RecordContent, CppObjectCommandRecord.RecordDescription))
        {
            return false;
        }

        Log.LogMessage(
            MessageImportance.High,
            $"Compiled {Path.GetFileName(work.SourcePath)} ({work.Arch}) in {sw.ElapsedMilliseconds} ms.");
        AddIntermediateItems(intermediateBag, artifacts);
        return true;
    }

    private bool LinkAndSignModules(NativeLinkTarget[] linkTargets, ConcurrentBag<ITaskItem> intermediateBag)
    {
        var dllItems = new ITaskItem[linkTargets.Length];

        for (var i = 0; i < linkTargets.Length; i++)
        {
            CancellationToken.ThrowIfCancellationRequested();
            var target = linkTargets[i];

            var linkSw = Stopwatch.StartNew();
            if (!Toolchain.TryLinkSharedLibrary(
                    target.UnitObjectPaths,
                    target.OutputDllPath,
                    target.Arch,
                    target.RunsOnNativeStacks,
                    Log,
                    CancellationToken,
                    _sanitizers))
            {
                return false;
            }

            linkSw.Stop();
            Log.LogMessage(
                MessageImportance.High,
                $"Linked {Path.GetFileName(target.OutputDllPath)} ({target.UnitObjectPaths.Length} unit(s)) " +
                $"in {linkSw.ElapsedMilliseconds} ms.");

            if (!ArtifactHelper.TrySignArtifact(target.OutputDllPath, Log))
            {
                return false;
            }

            dllItems[i] = CreateDllOutputItem(target.OutputDllPath);
        }

        SetOutputItems(dllItems);
        OutputIntermediateFiles = [.. intermediateBag];
        return true;
    }

    private static void AddIntermediateItems(ConcurrentBag<ITaskItem> intermediateBag, NativeUnitArtifacts artifacts)
    {
        intermediateBag.Add(new TaskItem(artifacts.ObjPath));
        intermediateBag.Add(new TaskItem(artifacts.RecordPath));
        if (artifacts.VcPdbPath is not null && File.Exists(artifacts.VcPdbPath))
        {
            intermediateBag.Add(new TaskItem(artifacts.VcPdbPath));
        }
    }

    private static TaskItem CreateDllOutputItem(string outputDllPath)
    {
        var item = new TaskItem(outputDllPath);
        item.SetMetadata("LogicalName", $"Kassyi.Curius.Kernels.{Path.GetFileName(outputDllPath)}");
        return item;
    }

    /// <summary>Gets the architecture name (<c>x64</c> or <c>arm64</c>) of the process that runs the build.</summary>
    internal static string HostArchitecture =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    private string[] GetTargetArchitectures() => CuriusMultiTarget ? ["x64", "arm64"] : [HostArchitecture];
}
