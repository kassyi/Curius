#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Kassyi.Curius.Compiler.Marshaling;
using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>The execution paths a differential test compares with the oracle.</summary>
[Flags]
public enum DiffPath
{
    /// <summary>No path.</summary>
    None = 0,

    /// <summary>The managed fallback of Tests.Cpu: the generator's C# rewrite of the kernel.</summary>
    Managed = 1,

    /// <summary>Alias for <see cref="Managed"/>.</summary>
    CpuManaged = Managed,

    /// <summary>The native CPU build of Tests.Cpu: the transpiled C++.</summary>
    Native = 2,

    /// <summary>Alias for <see cref="Native"/>.</summary>
    CpuNative = Native,

    /// <summary>The CUDA build of Tests.Cuda.</summary>
    Cuda = 4,
}

/// <summary>
/// The host operating systems a <see cref="KnownDivergence"/> appears on. The native path is built by the host C++
/// compiler (MSVC on Windows, GCC or Clang elsewhere), so undefined behavior and overload choices can differ between them.
/// </summary>
[Flags]
public enum DiffHost
{
    /// <summary>Windows (MSVC).</summary>
    Windows = 1,

    /// <summary>Every other host (GCC or Clang).</summary>
    Unix = 2,

    /// <summary>Every host.</summary>
    Any = Windows | Unix,
}

/// <summary>
/// The C++ compilers that build the native path. C++ leaves some orders unspecified that C# fixes, such as the order of
/// the arguments of a call, and the compilers choose differently, even on one host.
/// </summary>
[Flags]
public enum DiffCompiler
{
    /// <summary>No compiler, or one the harness does not know.</summary>
    None = 0,

    /// <summary>MSVC (<c>cl.exe</c>).</summary>
    Msvc = 1,

    /// <summary>GCC (<c>g++</c>).</summary>
    Gcc = 2,

    /// <summary>Clang for a target other than MSVC (<c>clang++</c> on Linux or macOS).</summary>
    Clang = 4,

    /// <summary>Clang for the MSVC target (<c>clang-cl</c>), which follows the MSVC ABI.</summary>
    ClangCl = 8,

    /// <summary>Every compiler.</summary>
    Any = Msvc | Gcc | Clang | ClangCl,
}

/// <summary>Runs a launch on one path.</summary>
/// <param name="Path">The path, as the report and <see cref="KnownDivergence"/> name it.</param>
/// <param name="Run">Runs the launch it is given on the path.</param>
/// <param name="Preflight">
/// Checks, once before any seed runs, that the path really is the one it names; throws
/// <see cref="DifferentialHarnessException"/> when it is not. <see langword="null"/> when there is nothing to check.
/// </param>
/// <param name="Compiler">
/// Returns the C++ compiler that built the path; <see cref="DiffCompiler.None"/> when the path has none or it is
/// unknown. Read only when an entry for the case names compilers.
/// </param>
public sealed record DiffPathRunner(
    DiffPath Path,
    Action<Action> Run,
    Action? Preflight = null,
    Func<DiffCompiler>? Compiler = null
)
{
    /// <summary>Gets the name the report prints: <c>managed</c>, <c>native</c> or <c>cuda</c>.</summary>
    public string Name => DiffPaths.Format(Path);
}

/// <summary>
/// The paths of this test process (each process compares its own paths with the oracle). Tests.Cpu runs the
/// managed and the native path, Tests.Cuda the CUDA path.
/// </summary>
public static partial class DiffPaths
{
    /// <summary>Gets the shared <see cref="RunDirect"/> delegate instance.</summary>
    public static Action<Action> DirectRunner { get; } = RunDirect;

    /// <summary>Gets the paths this build runs.</summary>
    public static IReadOnlyList<DiffPathRunner> Available { get; } = GetAvailablePaths();

    private static partial IReadOnlyList<DiffPathRunner> GetAvailablePaths();

    /// <summary>Gets a value indicating whether the current test assembly was built with <c>CuriusCheckedBuild=true</c>.</summary>
    public static bool IsCudaCheckedBuild { get; } = ResolveIsCudaCheckedBuild();

    /// <summary>
    /// Returns the execution paths on which runtime checks are expected to fire.
    /// When <paramref name="checkedBuildOnlyOnCuda"/> is <see langword="true"/> (e.g. for <c>[GpuUnchecked]</c> kernels),
    /// <see cref="DiffPath.Cuda"/> is included only when <see cref="IsCudaCheckedBuild"/> is <see langword="true"/>.
    /// </summary>
    public static DiffPath CheckedPaths(bool checkedBuildOnlyOnCuda = false) =>
        (!checkedBuildOnlyOnCuda || IsCudaCheckedBuild)
            ? (DiffPath.Managed | DiffPath.Native | DiffPath.Cuda)
            : (DiffPath.Managed | DiffPath.Native);

    /// <summary>Runs the launch on the calling thread: the launcher picks the native or CUDA module itself.</summary>
    /// <param name="launch">The launch.</param>
    public static void RunDirect(Action launch) => launch();

    /// <summary>Formats <paramref name="paths"/> using canonical lowercase path names (<c>managed</c>, <c>native</c>, <c>cuda</c>).</summary>
    public static string Format(DiffPath paths)
    {
        if (paths == DiffPath.None)
        {
            return "none";
        }

        var parts = new List<string>(3);
        if ((paths & DiffPath.Managed) != 0)
        {
            parts.Add("managed");
        }

        if ((paths & DiffPath.Native) != 0)
        {
            parts.Add("native");
        }

        if ((paths & DiffPath.Cuda) != 0)
        {
            parts.Add("cuda");
        }

        return string.Join(", ", parts);
    }

    /// <summary>
    /// Returns the native path for the kernels whose library is <paramref name="dllPath"/>. Its preflight fails when the
    /// launcher would not load that library, since the launcher then runs the managed fallback without a word and the
    /// "native" path would only repeat the managed one.
    /// </summary>
    /// <param name="dllPath">The native kernel library, as <see cref="NativeLibraryPath"/> returns it.</param>
    public static DiffPathRunner Native(string dllPath) =>
        new(DiffPath.Native, RunDirect, () => EnsureNativeLibrary(dllPath), () => NativeCompilerOf(dllPath));

    /// <summary>
    /// Returns the C++ compiler that built <paramref name="dllPath"/>, as the library names it
    /// (<c>__curius_native_compiler</c>); <see cref="DiffCompiler.None"/> when the library is missing, has no such
    /// export or names a compiler the harness does not know.
    /// </summary>
    /// <param name="dllPath">The native kernel library.</param>
    public static unsafe DiffCompiler NativeCompilerOf(string dllPath)
    {
        if (!File.Exists(dllPath) || !NativeLibrary.TryLoad(dllPath, out nint handle))
        {
            return DiffCompiler.None;
        }

        // TryLoad adds a reference to the library; free it once the name is copied out of the library's memory
        try
        {
            if (!NativeLibrary.TryGetExport(handle, NativeCompilerExport, out nint export))
            {
                return DiffCompiler.None;
            }

            var name = Marshal.PtrToStringUTF8(((delegate* unmanaged[Cdecl]<nint>)export)());
            return ParseCompiler(name);
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    /// <summary>
    /// Returns the compiler that <paramref name="name"/> (the value of <c>__curius_native_compiler</c>) names.
    /// </summary>
    /// <param name="name">
    /// The name; <see langword="null"/> or an unknown name gives <see cref="DiffCompiler.None"/>.
    /// </param>
    public static DiffCompiler ParseCompiler(string? name) => name switch
    {
        "msvc" => DiffCompiler.Msvc,
        "gcc" => DiffCompiler.Gcc,
        "clang" => DiffCompiler.Clang,
        "clang-cl" => DiffCompiler.ClangCl,
        _ => DiffCompiler.None,
    };

    private const string NativeCompilerExport = "__curius_native_compiler";

    /// <summary>
    /// Returns the path of the native kernel library that the generated launchers of <paramref name="assembly"/> load:
    /// <c>Kassyi.Curius.Kernels_{assembly}_{arch}.dll</c> next to the test assembly (the same name as
    /// <c>CpuKernelLoader.ModulePath</c> returns).
    /// </summary>
    /// <param name="assembly">The assembly that declares the kernels.</param>
    public static string NativeLibraryPath(Assembly assembly)
    {
        string name = assembly.GetName().Name ?? throw new ArgumentException("the assembly has no name", nameof(assembly));
        string arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "_arm64" : "_x64";
        return Path.Combine(AppContext.BaseDirectory, $"{AotModuleNames.GetArtifactFileStem(name)}{arch}.dll");
    }

    /// <summary>Throws when a launch on this thread would not load <paramref name="dllPath"/>.</summary>
    /// <param name="dllPath">The native kernel library.</param>
    /// <exception cref="DifferentialHarnessException">The library is missing, or managed execution is selected for this flow.</exception>
    public static void EnsureNativeLibrary(string dllPath)
    {
        if (!CpuKernelLoader.ShouldUseManagedExecution(dllPath))
        {
            return;
        }

        throw new DifferentialHarnessException(
            GpuExecution.Current == KernelExecution.Managed
                ? $"managed execution is selected for this flow ({nameof(GpuExecution)}.{nameof(GpuExecution.Use)}({nameof(KernelExecution)}.{nameof(KernelExecution.Managed)})); the Native path would run managed"
                : $"native library not found: {dllPath}; the Native path would run managed"
        );
    }

    private static bool ResolveIsCudaCheckedBuild()
    {
        foreach (var attr in typeof(DiffPaths).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attr.Key, "CuriusCheckedBuild", StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(attr.Value, "true", StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }
}
