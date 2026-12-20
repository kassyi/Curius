namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>
/// The parts of an LLVM installation that a freestanding build uses: the driver and the linker next to it. The OpenMP
/// runtime is not needed, because a freestanding module links no runtime.
/// </summary>
/// <param name="ClangClPath">The full path of <c>clang-cl.exe</c>.</param>
/// <param name="LldLinkPath">The full path of <c>lld-link.exe</c> in the same folder.</param>
public sealed record FreestandingLlvmInstallation(string ClangClPath, string LldLinkPath);
