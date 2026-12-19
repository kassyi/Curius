namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>A usable LLVM installation: the driver and the OpenMP runtime that goes next to the native module.</summary>
/// <param name="ClangClPath">The full path of <c>clang-cl.exe</c>.</param>
/// <param name="OpenMpRuntimePath">The full path of <c>libomp.dll</c>.</param>
/// <param name="OpenMpImportLibraryPath">The full path of <c>libomp.lib</c>.</param>
public sealed record ClangClInstallation(
    string ClangClPath,
    string OpenMpRuntimePath,
    string OpenMpImportLibraryPath);
