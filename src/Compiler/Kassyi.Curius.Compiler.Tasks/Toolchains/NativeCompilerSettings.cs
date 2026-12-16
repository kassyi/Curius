namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>Parses and renders the <c>CuriusNativeCompiler</c> and <c>CuriusNativeInstructionSet</c> values.</summary>
internal static class NativeCompilerSettings
{
    /// <summary>Parses <c>CuriusNativeCompiler</c>; empty or white space means <see cref="NativeCompilerKind.Msvc"/>.</summary>
    public static bool TryParseCompiler(string? value, out NativeCompilerKind kind)
    {
        var trimmed = (value ?? string.Empty).AsSpan().Trim();
        kind = NativeCompilerKind.Msvc;
        if (trimmed.IsEmpty || trimmed.Equals("Msvc".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmed.Equals("ClangCl".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            kind = NativeCompilerKind.ClangCl;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses <c>CuriusNativeInstructionSet</c>; empty means the baseline for MSVC and <c>x86-64-v3</c> for clang-cl.
    /// </summary>
    public static bool TryParseInstructionSet(
        string? value,
        NativeCompilerKind compiler,
        out NativeInstructionSet set)
    {
        var trimmed = (value ?? string.Empty).AsSpan().Trim();
        if (trimmed.IsEmpty)
        {
            set = compiler == NativeCompilerKind.ClangCl ? NativeInstructionSet.X8664V3 : NativeInstructionSet.X8664;
            return true;
        }

        if (trimmed.Equals("x86-64".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            set = NativeInstructionSet.X8664;
            return true;
        }

        if (trimmed.Equals("x86-64-v3".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            set = NativeInstructionSet.X8664V3;
            return true;
        }

        if (trimmed.Equals("x86-64-v4".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            set = NativeInstructionSet.X8664V4;
            return true;
        }

        set = NativeInstructionSet.X8664;
        return false;
    }

    public static string GetLevelName(NativeInstructionSet set) => set switch
    {
        NativeInstructionSet.X8664V3 => "x86-64-v3",
        NativeInstructionSet.X8664V4 => "x86-64-v4",
        _ => "x86-64"
    };

    /// <summary>The clang-cl flag (with its leading space) that sets the level; empty for the baseline.</summary>
    public static string GetMarchFlag(NativeInstructionSet set) => set switch
    {
        NativeInstructionSet.X8664V3 => " /clang:-march=x86-64-v3",
        NativeInstructionSet.X8664V4 => " /clang:-march=x86-64-v4",
        _ => string.Empty
    };

    /// <summary>The number of the level the CPU guard checks: 0 (no guard), 3 or 4.</summary>
    public static int GetGuardLevel(NativeInstructionSet set) => set switch
    {
        NativeInstructionSet.X8664V3 => 3,
        NativeInstructionSet.X8664V4 => 4,
        _ => 0
    };
}
