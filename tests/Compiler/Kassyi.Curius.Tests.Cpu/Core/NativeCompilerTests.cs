#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Tests.Shared.Differential;
using Xunit;

namespace Kassyi.Curius.Tests.Cpu.Core;

/// <summary>
/// Whether the build used the native compiler that <c>CuriusNativeCompiler</c> names: a build with
/// <c>CuriusNativeCompiler=ClangCl</c> must produce a module for x86-64-v3 with the OpenMP runtime of LLVM next to it,
/// and any other build the MSVC module without either. A property that the build ignores turns it red.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Runtime)]
public class NativeCompilerTests
{
    private static readonly string s_dllPath = DiffPaths.NativeLibraryPath(typeof(NativeCompilerTests).Assembly);

    // Whether this build compiled the native modules with clang-cl (CuriusNativeCompiler=ClangCl)
    internal static bool IsClangClBuild() =>
        string.Equals(ReadBuildProperty("CuriusNativeCompiler"), "ClangCl", StringComparison.OrdinalIgnoreCase);

    // The level the module must name: x86-64-v3 unless CuriusNativeInstructionSet says otherwise, none for the baseline
    private static string? ExpectedClangClLevel()
    {
        var level = ReadBuildProperty("CuriusNativeInstructionSet") ?? "x86-64-v3";
        if (string.Equals(level, "x86-64", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // The build accepts the property in any letter case, and the module names the level in lower case
        string[] levels = ["x86-64-v3", "x86-64-v4"];
        return levels.FirstOrDefault(name => string.Equals(name, level, StringComparison.OrdinalIgnoreCase)) ?? level;
    }

    // Trimmed, and null when empty or white space, as NativeCompilerSettings reads the property in the build
    private static string? ReadBuildProperty(string name)
    {
        var value = typeof(NativeCompilerTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => string.Equals(a.Key, name, StringComparison.OrdinalIgnoreCase))
            ?.Value;
        var trimmed = value.AsSpan().Trim();
        return trimmed.IsEmpty ? null : trimmed.ToString();
    }

    // The name stands in the import table as ASCII text
    private static bool ImportsMsvcOpenMp(ReadOnlySpan<byte> module) =>
        module.IndexOf("VCOMP140.DLL"u8) >= 0 || module.IndexOf("vcomp140.dll"u8) >= 0;

    private static bool IsLoaded(string moduleName) =>
        Process.GetCurrentProcess().Modules
            .Cast<ProcessModule>()
            .Any(m => string.Equals(m.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase));

    [SkippableFact]
    [Platform(TestPlatform.Windows)]
    [Scenario(TestScenario.HappyPath)]
    public void NativeModule_ClangClBuild_ImportsLlvmOpenMp()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "clang-cl builds the native module on Windows only.");
        DiffPaths.EnsureNativeLibrary(s_dllPath);
        var buffer = new int[4];
        var output = new int[4];
        NativeStackKernels.LaunchNeighbourKernel(buffer, output, blockDimX: 4);

        var module = File.ReadAllBytes(s_dllPath);
        var level = NativeModuleCpuLevel.ReadRequiredLevel(module);
        var libomp = Path.Combine(Path.GetDirectoryName(s_dllPath) ?? string.Empty, "libomp.dll");
        if (IsClangClBuild())
        {
            Assert.Equal(ExpectedClangClLevel(), level);
            Assert.True(File.Exists(libomp), "libomp.dll is not next to the native module");
            Assert.True(IsLoaded("libomp.dll"));
            // The import table of the module, not the process: another test may have loaded the MSVC runtime
            Assert.False(ImportsMsvcOpenMp(module));
        }
        else
        {
            Assert.Null(level);
            Assert.True(ImportsMsvcOpenMp(module));
            Assert.False(File.Exists(libomp), "an MSVC build must not copy libomp.dll");
        }
    }
}
