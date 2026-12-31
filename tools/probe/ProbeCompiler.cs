namespace Kassyi.Curius.Tools.Probe;

/// <summary>Finds out which C++ compiler built the native kernels.</summary>
internal static class ProbeCompiler
{
    private const string CompilerLine = "compiler=";

    /// <summary>
    /// Returns the name of the compiler from the records that the build of Curius writes next to each object file:
    /// <c>MSVC</c> for <c>cl</c>, else the file name of the compiler, such as <c>g++</c>. Without a record, or when they
    /// name several compilers, the answer is <see langword="null"/>.
    /// </summary>
    /// <param name="objectDir">The directory of the intermediate files of the project.</param>
    public static string? Read(string objectDir)
    {
        if (!Directory.Exists(objectDir))
        {
            return null;
        }

        string? found = null;
        foreach (string record in Directory.EnumerateFiles(objectDir, "*.record", SearchOption.AllDirectories))
        {
            string? name = null;
            foreach (string line in File.ReadLines(record))
            {
                if (line.StartsWith(CompilerLine, StringComparison.Ordinal))
                {
                    name = Path.GetFileName(line[CompilerLine.Length..]);
                    break;
                }
            }

            if (string.IsNullOrEmpty(name) || (found is not null && found != name))
            {
                return null;
            }

            found = name;
        }

        const string Extension = ".exe";
        return string.Equals(found, "cl.exe", StringComparison.OrdinalIgnoreCase) ? "MSVC"
            : found?.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) == true ? found[..^Extension.Length]
            : found;
    }
}
