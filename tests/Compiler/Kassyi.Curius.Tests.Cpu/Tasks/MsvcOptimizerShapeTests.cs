#nullable enable
using System.Runtime.InteropServices;
using Kassyi.Curius.Compiler.Tasks.Helpers;
using Kassyi.Curius.Compiler.Tasks.Toolchains;
using Microsoft.Build.Utilities;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Tasks;

/// <summary>
/// Builds the integer shapes that MSVC's global optimizer (<c>/Og</c>, part of <c>/O2</c>) miscompiles (#1078) as
/// standalone C++ (<c>TestCases/Tasks/MsvcOptimizerShapes.cpp</c>) with the flags of <see cref="MsvcToolchain"/> and
/// of <see cref="ClangClToolchain"/>, and
/// checks the values at run time. The C++ file proves each expected value with a <c>static_assert</c>, so a different
/// value is a miscompile. This guards the flags themselves, apart from what Curius emits and how MSVC inlines it into a
/// launcher (the differential cases of <c>NativeOptimizerDifferentialTests</c> depend on both).
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Scenario(TestScenario.Boundary)]
public sealed class MsvcOptimizerShapeTests
{
    static MsvcOptimizerShapeTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    [SkippableTheory]
    [InlineData(NativeCompilerKind.Msvc)]
    [InlineData(NativeCompilerKind.ClangCl)]
    [Platform(TestPlatform.Windows)]
    public unsafe void NativeToolchain_OptimizerShapes_KeepTheirCppValues(NativeCompilerKind compiler)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "MSVC builds the native module on Windows only.");
        Skip.IfNot(RuntimeInformation.ProcessArchitecture == Architecture.X64, "The shapes are checked on x64.");

        var engine = new MockBuildEngine();
        var log = new TaskLoggingHelper(engine, nameof(MsvcOptimizerShapeTests));
        INativeToolchain toolchain = compiler == NativeCompilerKind.ClangCl
            ? new ClangClToolchain(ProcessRunner.Default, NativeInstructionSet.X8664V3)
            : new MsvcToolchain(ProcessRunner.Default);
        var prepared = toolchain.PrepareEnvironment(["x64"], log);
        Skip.If(
            prepared != ToolchainPreparationResult.Ready &&
            !(compiler == NativeCompilerKind.ClangCl && Environment.GetEnvironmentVariable("CI") == "true"),
            $"{toolchain.Name} is not available.");
        Assert.Equal(ToolchainPreparationResult.Ready, prepared);

        var directory = Path.Combine(Path.GetTempPath(), "curius-msvc-shapes-" + Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var source = Path.Combine(directory, "shapes.cpp");
            File.WriteAllText(source, RoslynTestUtility.ReadTestCase("Tasks/MsvcOptimizerShapes.cpp"));
            var library = Path.Combine(directory, "shapes.dll");
            foreach (var runtime in toolchain.RuntimeLibraries)
            {
                File.Copy(runtime, Path.Combine(directory, Path.GetFileName(runtime)));
            }

            Assert.True(
                toolchain.TryCompileCppToSharedLibrary(source, library, "x64", runsOnNativeStacks: false, log),
                string.Join(Environment.NewLine, engine.LoggedErrors));

            var handle = NativeLibrary.Load(library);
            try
            {
                var negateThenDivide = (delegate* unmanaged<int, long>)NativeLibrary.GetExport(
                    handle,
                    "CuriusNegateThenDivide");
                var shortWidenedTwice = (delegate* unmanaged<int*, int, ulong>)NativeLibrary.GetExport(
                    handle,
                    "CuriusShortWidenedTwice");
                var shortIncrementPicksPointer = (delegate* unmanaged<int, int>)NativeLibrary.GetExport(
                    handle,
                    "CuriusShortIncrementPicksPointer");
                var sbyteSubtractPicksPointer = (delegate* unmanaged<int, int>)NativeLibrary.GetExport(
                    handle,
                    "CuriusSByteSubtractPicksPointer");

                // The expected values are those of the static_asserts in the C++ file
                Assert.Equal(-(long)0x4000_0000, negateThenDivide(int.MinValue));
                int* minusOne = stackalloc int[] { 0, -1 };
                Assert.Equal(0x0835_6830_B4EB_6AD4UL, shortWidenedTwice(minusOne, 1));
                Assert.Equal(short.MinValue, shortIncrementPicksPointer(short.MaxValue));
                Assert.Equal(20, sbyteSubtractPicksPointer(-2));
            }
            finally
            {
                NativeLibrary.Free(handle);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
