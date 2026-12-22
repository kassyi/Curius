using System.Text;

namespace Kassyi.Curius.Compiler.Tasks.Toolchains;

/// <summary>
/// Finds a usable LLVM installation for <see cref="ClangClToolchain"/>: a <c>bin\clang-cl.exe</c> with
/// <c>bin\libomp.dll</c> next to it and <c>lib\libomp.lib</c> beside the <c>bin</c> folder. PATH is not searched,
/// so the user can tell which one was chosen.
/// </summary>
// tools/collect-env/ToolchainProbe.cs repeats the candidate list below; keep both in sync.
internal static class ClangClLocator
{
    /// <summary>
    /// Returns the first usable candidate: the override alone when it is set, else
    /// <c>%ProgramFiles%\LLVM</c>, then the Visual Studio component (<c>VCINSTALLDIR\Tools\Llvm\x64</c>).
    /// </summary>
    /// <param name="overridePath">The <c>CuriusClangClPath</c> value, or empty.</param>
    /// <param name="vcvarsEnvironment">The Visual Studio environment (for <c>VCINSTALLDIR</c>).</param>
    /// <param name="probedDescription">The candidates tried, as <c>path (reason)</c> joined by <c>; </c>.</param>
    public static ClangClInstallation? Find(
        string? overridePath,
        Dictionary<string, string>? vcvarsEnvironment,
        out string probedDescription)
    {
        var probed = new StringBuilder();
        foreach (var candidate in EnumerateCandidates(overridePath, vcvarsEnvironment))
        {
            var reason = Probe(candidate, out var installation);
            if (installation is not null)
            {
                probedDescription = probed.ToString();
                return installation;
            }

            if (probed.Length > 0)
            {
                probed.Append("; ");
            }

            probed.Append(candidate).Append(" (").Append(reason).Append(')');
        }

        probedDescription = probed.ToString();
        return null;
    }

    /// <summary>
    /// Returns the installation for a freestanding build: the override alone when it is set, else
    /// <c>%ProgramFiles%\LLVM</c>. The Visual Studio component is not searched, because a freestanding build does not
    /// start the Visual Studio environment that names it. A candidate needs <c>lld-link.exe</c> beside
    /// <c>clang-cl.exe</c>.
    /// </summary>
    /// <param name="overridePath">The <c>CuriusClangClPath</c> value, or empty.</param>
    /// <param name="probedDescription">The candidates tried, as <c>path (reason)</c> joined by <c>; </c>.</param>
    public static FreestandingLlvmInstallation? FindFreestanding(string? overridePath, out string probedDescription)
    {
        var probed = new StringBuilder();
        foreach (var candidate in EnumerateCandidates(overridePath, vcvarsEnvironment: null))
        {
            var reason = ProbeFreestanding(candidate, out var installation);
            if (installation is not null)
            {
                probedDescription = probed.ToString();
                return installation;
            }

            if (probed.Length > 0)
            {
                probed.Append("; ");
            }

            probed.Append(candidate).Append(" (").Append(reason).Append(')');
        }

        probedDescription = probed.ToString();
        return null;
    }

    private static string ProbeFreestanding(string clangClPath, out FreestandingLlvmInstallation? installation)
    {
        installation = null;
        if (!File.Exists(clangClPath))
        {
            return "not found";
        }

        var linker = Path.Combine(Path.GetDirectoryName(clangClPath) ?? string.Empty, "lld-link.exe");
        if (!File.Exists(linker))
        {
            return "no lld-link.exe beside it";
        }

        installation = new FreestandingLlvmInstallation(clangClPath, linker);
        return string.Empty;
    }

    private static List<string> EnumerateCandidates(
        string? overridePath,
        Dictionary<string, string>? vcvarsEnvironment)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return [overridePath.AsSpan().Trim().ToString()];
        }

        var candidates = new List<string>(2);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrEmpty(programFiles))
        {
            candidates.Add(Path.Combine(programFiles, "LLVM", "bin", "clang-cl.exe"));
        }

        if (vcvarsEnvironment is not null &&
            vcvarsEnvironment.TryGetValue("VCINSTALLDIR", out var vcInstallDir) &&
            !string.IsNullOrWhiteSpace(vcInstallDir))
        {
            candidates.Add(Path.Combine(vcInstallDir, "Tools", "Llvm", "x64", "bin", "clang-cl.exe"));
        }

        return candidates;
    }

    private static string Probe(string clangClPath, out ClangClInstallation? installation)
    {
        installation = null;
        if (!File.Exists(clangClPath))
        {
            return "not found";
        }

        var binDir = Path.GetDirectoryName(clangClPath) ?? string.Empty;
        var runtime = Path.Combine(binDir, "libomp.dll");
        if (!File.Exists(runtime))
        {
            return @"no bin\libomp.dll";
        }

        var importLibrary = Path.GetFullPath(Path.Combine(binDir, "..", "lib", "libomp.lib"));
        if (!File.Exists(importLibrary))
        {
            return @"no lib\libomp.lib";
        }

        installation = new ClangClInstallation(clangClPath, runtime, importLibrary);
        return string.Empty;
    }
}
