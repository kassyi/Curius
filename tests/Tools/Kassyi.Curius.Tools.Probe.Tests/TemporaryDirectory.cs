#nullable enable

namespace Kassyi.Curius.Tools.Probe.Tests;

/// <summary>A new directory that is deleted at the end of the test.</summary>
internal sealed class TemporaryDirectory : IDisposable
{
    /// <summary>The full path of the directory.</summary>
    public string FullPath { get; } = Directory.CreateTempSubdirectory("curius-probe-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(FullPath, recursive: true);
}
