namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>The compiler that builds the native CPU module on Windows (<c>CuriusNativeCompiler</c>).</summary>
public enum NativeCompilerKind
{
    /// <summary>The MSVC <c>cl.exe</c>; the default.</summary>
    Msvc,

    /// <summary>The LLVM <c>clang-cl.exe</c>, on top of the MSVC environment.</summary>
    ClangCl
}
