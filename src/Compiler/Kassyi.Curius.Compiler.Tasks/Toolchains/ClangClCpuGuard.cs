namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>
/// The CPU level guard that links into a clang-cl native module built above the x86-64 baseline: the DLL entry point
/// checks CPUID and XCR0 before the C runtime and the code built for the higher level run, and refuses the load
/// (ERROR_DLL_INIT_FAILED) on a CPU that lacks a feature. The guard object is built for the baseline.
/// </summary>
internal static class ClangClCpuGuard
{
    private const string FileStem = "curius-cpu-guard";

    private const string Source = """
        // The CPU level guard of a clang-cl native module. Compiled for the x86-64 baseline (no -march) and /GS-, linked
        // with /ENTRY:__curius_dll_entry, so it runs before the C runtime and before any code built for the higher level.
        // CURIUS_REQUIRED_LEVEL: 3 (x86-64-v3) or 4 (x86-64-v4).
        #include <stdint.h>
        #include <cpuid.h>

        #if !defined(CURIUS_REQUIRED_LEVEL) || (CURIUS_REQUIRED_LEVEL != 3 && CURIUS_REQUIRED_LEVEL != 4)
        #error CURIUS_REQUIRED_LEVEL must be 3 or 4
        #endif

        extern "C" int __stdcall _DllMainCRTStartup(void* instance, unsigned long reason, void* reserved);

        // The level the module needs, read by the managed loader from the section before it loads the module
        #pragma section(".gsisa", read)
        extern "C" __declspec(allocate(".gsisa")) const char __curius_required_isa[16] =
        #if CURIUS_REQUIRED_LEVEL == 3
            "x86-64-v3";
        #else
            "x86-64-v4";
        #endif

        // Whether the CPUID words and XCR0 hold every feature of the level (x86-64 psABI levels; v3 includes v2)
        extern "C" __declspec(dllexport) int __curius_cpu_level_satisfied(
            uint32_t level, uint32_t leaf1Ecx, uint32_t leaf7Ebx, uint32_t ext1Ecx, uint64_t xcr0)
        {
            // SSE3 SSSE3 FMA CMPXCHG16B SSE4.1 SSE4.2 MOVBE POPCNT OSXSAVE AVX F16C
            const uint32_t leaf1 = 0x38d83201u;
            // BMI1 AVX2 BMI2, and for v4 AVX512F AVX512DQ AVX512CD AVX512BW AVX512VL
            const uint32_t leaf7 = level >= 4 ? 0xd0030128u : 0x00000128u;
            // LAHF-SAHF LZCNT
            const uint32_t ext1 = 0x21u;
            // SSE and AVX state, and for v4 the opmask and ZMM states
            const uint64_t state = level >= 4 ? 0xe6u : 0x06u;
            return (leaf1Ecx & leaf1) == leaf1 && (leaf7Ebx & leaf7) == leaf7 && (ext1Ecx & ext1) == ext1 &&
                   (xcr0 & state) == state;
        }

        static int __curius_cpu_has_required_level()
        {
            unsigned int eax, ebx, ecx, edx;
            __cpuid(0, eax, ebx, ecx, edx);
            const unsigned int maxLeaf = eax;
            __cpuid(0x80000000u, eax, ebx, ecx, edx);
            const unsigned int maxExtLeaf = eax;
            if (maxLeaf < 7 || maxExtLeaf < 0x80000001u)
            {
                return 0;
            }

            __cpuid(1, eax, ebx, ecx, edx);
            const uint32_t leaf1Ecx = ecx;
            // XGETBV faults when the OS has not enabled XSAVE (OSXSAVE, bit 27)
            if ((leaf1Ecx & (1u << 27)) == 0)
            {
                return 0;
            }

            __cpuid_count(7, 0, eax, ebx, ecx, edx);
            const uint32_t leaf7Ebx = ebx;
            __cpuid(0x80000001u, eax, ebx, ecx, edx);
            const uint32_t ext1Ecx = ecx;
            uint32_t xcr0Low, xcr0High;
            __asm__ volatile("xgetbv" : "=a"(xcr0Low), "=d"(xcr0High) : "c"(0));
            const uint64_t xcr0 = ((uint64_t)xcr0High << 32) | xcr0Low;
            return __curius_cpu_level_satisfied(CURIUS_REQUIRED_LEVEL, leaf1Ecx, leaf7Ebx, ext1Ecx, xcr0);
        }

        // Set when the attach reached the C runtime; a refused attach is followed by a DLL_PROCESS_DETACH call (0) that must
        // not reach a C runtime that never started
        static int s_crtAttached;

        // DLL_PROCESS_ATTACH is 1; ERROR_DLL_INIT_FAILED reaches the loader when this returns 0
        extern "C" int __stdcall __curius_dll_entry(void* instance, unsigned long reason, void* reserved)
        {
            if (reason == 1)
            {
                if (!__curius_cpu_has_required_level())
                {
                    return 0;
                }

                s_crtAttached = 1;
            }
            else if (reason == 0 && !s_crtAttached)
            {
                return 1;
            }

            return _DllMainCRTStartup(instance, reason, reserved);
        }

        """;

    /// <summary>
    /// Writes the guard source into <paramref name="objectDirectory"/> (when its content differs) and compiles it for
    /// the level unless the command record says the object is current.
    /// </summary>
    /// <returns>The path of the guard object, or <see langword="null"/> when the compilation failed.</returns>
    public static string? EnsureObject(
        ClangClToolchain toolchain,
        string objectDirectory,
        NativeInstructionSet set,
        TaskLoggingHelper log,
        CancellationToken cancellationToken)
    {
        var level = NativeCompilerSettings.GetGuardLevel(set);
        if (level == 0)
        {
            return null;
        }

        Directory.CreateDirectory(objectDirectory);
        var sourcePath = Path.Combine(objectDirectory, FileStem + ".cpp");
        var objPath = Path.Combine(objectDirectory, $"{FileStem}-v{level}.obj");
        var recordPath = objPath + CppObjectCommandRecord.FileExtension;
        try
        {
            if (!File.Exists(sourcePath) || !string.Equals(File.ReadAllText(sourcePath), Source, StringComparison.Ordinal))
            {
                File.WriteAllText(sourcePath, Source);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogError($"Failed to write the CPU level guard source {sourcePath}: {ex.Message}");
            return null;
        }

        var args = BuildArguments(level, sourcePath, objPath);
        var identity = toolchain.GetCompilerIdentity("x64", cancellationToken);
        var record = CppObjectCommandRecord.Build(
            "x64",
            identity,
            args,
            CppObjectCommandRecord.ComputeFileSha256Hex(sourcePath, CppObjectCommandRecord.MissingUnitSentinel),
            CppObjectCommandRecord.MissingHeaderSentinel);
        if (NativeToolchainHelper.HasNonEmptyFile(objPath) &&
            CommandRecordFile.IsCurrent(log, recordPath, record, CppObjectCommandRecord.RecordDescription))
        {
            return objPath;
        }

        if (!CommandRecordFile.TryDelete(log, recordPath, CppObjectCommandRecord.RecordDescription))
        {
            return null;
        }

        log.LogMessage(MessageImportance.Normal, $"Compiling the CPU level guard for x86-64-v{level}: {sourcePath}");
        if (!toolchain.TryRunClangCl("guard compile", args, "x64", sourcePath, objPath, log, cancellationToken) ||
            !CommandRecordFile.TryWrite(log, recordPath, record, CppObjectCommandRecord.RecordDescription))
        {
            return null;
        }

        return objPath;
    }

    // No -march: the guard must run on a CPU below the level. /GS- because it runs before the security cookie exists,
    // /EHs- because it uses no exceptions.
    internal static string BuildArguments(int level, string sourcePath, string objPath) =>
        $"{ClangClToolchain.X64TargetFlag} /c /nologo /std:c++17 /O2 /GS- /EHs- " +
        $"/DCURIUS_REQUIRED_LEVEL={level} \"{sourcePath}\" /Fo:\"{objPath}\"";
}
