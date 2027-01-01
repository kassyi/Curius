namespace Kassyi.Curius.Tools.Probe;

/// <summary>
/// The output of the builds of one configuration, or of the plain C# build, in one file. A file for each build would not
/// do: a worker sends back a limited number of files, and those of an earlier run that are still on this machine would
/// stay between the new ones.
/// </summary>
internal sealed class ProbeLog
{
    private readonly string _path;
    private readonly string _shownPath;

    /// <summary>Creates the file, in place of the one of an earlier run.</summary>
    /// <param name="repoRoot">The working tree, which the messages name the file relative to.</param>
    /// <param name="path">The file.</param>
    public ProbeLog(string repoRoot, string path)
    {
        _path = path;
        _shownPath = KernelBatchWorkspace.PathIn(repoRoot, path);
        File.WriteAllText(path, string.Empty);
    }

    /// <summary>Adds the output of a build and returns its place for a message.</summary>
    /// <param name="build">The name of the build, such as <c>build 1</c>.</param>
    /// <param name="text">The output.</param>
    public string Add(string build, string text)
    {
        File.AppendAllText(_path, $"=== {build}: {text}{Environment.NewLine}");
        return $"{_shownPath} ({build})";
    }
}
