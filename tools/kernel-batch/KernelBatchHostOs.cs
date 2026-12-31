namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>The <c>bin/&lt;os&gt;</c> and <c>obj/&lt;os&gt;</c> folder name of this host, as <c>Directory.Build.props</c> sets <c>CuriusHostOs</c>.</summary>
public static class KernelBatchHostOs
{
    /// <summary>Gets <c>win</c>, <c>linux</c>, <c>osx</c> or <c>unix</c>.</summary>
    public static string Name { get; } =
        OperatingSystem.IsWindows() ? "win" :
        OperatingSystem.IsLinux() ? "linux" :
        OperatingSystem.IsMacOS() ? "osx" : "unix";
}
