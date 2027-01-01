using System.Text;

namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>Writes the files that every batch project needs.</summary>
public static class KernelBatchWorkspace
{
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Returns the <c>Directory.Build.props</c> of a batch directory. It keeps out the props of the repository root and
    /// sets the output directories that <see cref="KernelBatchProject.Create"/> expects.
    /// </summary>
    public static string BuildDirectoryBuildProps() =>
        """
        <Project>
          <!-- Isolated temporary fuzz batch build configuration: stops root analyzer/StyleCop inheritance. -->
          <PropertyGroup>
            <CuriusHostOs Condition="$([MSBuild]::IsOSPlatform('Windows'))">win</CuriusHostOs>
            <CuriusHostOs Condition="'$(CuriusHostOs)' == '' and $([MSBuild]::IsOSPlatform('Linux'))">linux</CuriusHostOs>
            <CuriusHostOs Condition="'$(CuriusHostOs)' == '' and $([MSBuild]::IsOSPlatform('OSX'))">osx</CuriusHostOs>
            <CuriusHostOs Condition="'$(CuriusHostOs)' == ''">unix</CuriusHostOs>

            <BaseOutputPath>bin\$(CuriusHostOs)\$(MSBuildProjectName)\</BaseOutputPath>
            <BaseIntermediateOutputPath>obj\$(CuriusHostOs)\$(MSBuildProjectName)\</BaseIntermediateOutputPath>
            <DefaultItemExcludes>$(DefaultItemExcludes);bin\**;obj\**;findings\**</DefaultItemExcludes>

            <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
            <GenerateDocumentationFile>false</GenerateDocumentationFile>
            <CuriusExportDeviceCode>false</CuriusExportDeviceCode>
            <CuriusGenerateSnapshotTestCases>false</CuriusGenerateSnapshotTestCases>
            <NoWarn>$(NoWarn);CURI5001;CURI5002;CS0162;CS0169;CS0219;CS1591;CS1717;CS1718;CS8019;CS8321;SA1600</NoWarn>
          </PropertyGroup>
        </Project>
        """;

    /// <summary>Returns <paramref name="path"/> with <c>/</c> for each <c>\</c>.</summary>
    public static string NormalizeSlashes(string path) =>
        string.Create(path.Length, path, static (span, src) =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                span[i] = c == '\\' ? '/' : c;
            }
        });

    /// <summary>
    /// Returns <paramref name="path"/> for a message: relative to <paramref name="repoRoot"/> and with <c>/</c> when it
    /// lies below it, so that the message is the same on each machine.
    /// </summary>
    public static string PathIn(string repoRoot, string path)
    {
        string relative = Path.GetRelativePath(repoRoot, path);
        return Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal)
            ? path
            : NormalizeSlashes(relative);
    }

    /// <summary>Writes a file unless it holds <paramref name="content"/> already, so that a build stays incremental.</summary>
    public static void WriteIfChanged(string path, string content)
    {
        if (File.Exists(path))
        {
            string existing = File.ReadAllText(path, s_utf8NoBom);
            if (string.Equals(existing, content, StringComparison.Ordinal))
            {
                return;
            }
        }

        File.WriteAllText(path, content, s_utf8NoBom);
    }
}
