#nullable enable
using System;
using Kassyi.Curius.Tests.Cpu.Core;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Tests of the compiler name that a native kernel library exports. They load the library, which is state of the whole
/// process, so they run one after another.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class NativeCompilerExportTests
{
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void NativeCompilerOf_KernelLibraryOfThisAssembly_NamesTheHostCompiler()
    {
        // An entry that names compilers needs the native library to name the one that built it; without the export the
        // run of such an entry stops, so this checks the export on the library the native path loads
        // mutant: Platform.hpp __curius_native_compiler returns "unknown", or "msvc" for clang-cl
        var compiler = DiffPaths.NativeCompilerOf(DiffPaths.NativeLibraryPath(typeof(DiffPaths).Assembly));

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(NativeCompilerTests.IsClangClBuild() ? DiffCompiler.ClangCl : DiffCompiler.Msvc, compiler);
        }
        else
        {
            Assert.True(compiler is DiffCompiler.Gcc or DiffCompiler.Clang, $"the native library names {compiler}");
        }
    }
}
