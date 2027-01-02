namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>A batch project and the files its Debug build writes.</summary>
/// <param name="ProjectPath">The <c>.csproj</c> file.</param>
/// <param name="OutputDll">The assembly the build writes, which <c>dotnet exec</c> runs.</param>
/// <param name="AssetsFile">The <c>project.assets.json</c> of the restore; the build skips a restore it finds.</param>
public sealed record KernelBatchProject(string ProjectPath, string OutputDll, string AssetsFile)
{
    /// <summary>
    /// Returns the project <paramref name="name"/> of <paramref name="workDir"/>. The output and intermediate
    /// directories are those of <see cref="KernelBatchWorkspace.BuildDirectoryBuildProps"/> (<c>bin/&lt;os&gt;/&lt;project&gt;/</c>,
    /// <c>obj/&lt;os&gt;/&lt;project&gt;/</c>); the project must target <c>net10.0</c>.
    /// </summary>
    public static KernelBatchProject Create(string workDir, string name) =>
        new(
            ProjectPath: Path.Combine(workDir, name + ".csproj"),
            OutputDll: Path.Combine(
                workDir, "bin", KernelBatchHostOs.Name, name, KernelBatchBuild.Configuration, "net10.0", name + ".dll"),
            AssetsFile: Path.Combine(workDir, "obj", KernelBatchHostOs.Name, name, "project.assets.json"));

    /// <summary>
    /// Whether the library of the native kernels stands next to <see cref="OutputDll"/>. Without a C++ compiler a build
    /// can skip that library and still succeed. Its name ends in <c>.dll</c> on every system.
    /// </summary>
    public bool HasNativeKernels() =>
        Directory.GetFiles(Path.GetDirectoryName(OutputDll) ?? string.Empty, "Kassyi.Curius.Kernels_*.dll").Length > 0;
}
