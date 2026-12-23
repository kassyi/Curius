#nullable enable
namespace Kassyi.Curius.Tests.Infrastructure.Tests;

/// <summary>
/// Keeps the directory of the memory snapshots in step with the CI workflow that uploads them.
/// </summary>
public class MemoryDumpTests
{
    // CI ignores an artifact path without files, so a wrong path loses the snapshot of a breach and nothing fails.
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void OutputDirectory_EveryMemoryDiagnosticsUploadOfCi_NamesIt()
    {
        var uploads = 0;
        var uploadsNamingIt = 0;
        var inUpload = false;
        foreach (string line in File.ReadLines(RepositoryPaths.Combine(".github", "workflows", "gpu-tests.yml")))
        {
            ReadOnlySpan<char> text = line.AsSpan().Trim();
            if (text.StartsWith("- name: ", StringComparison.Ordinal))
            {
                inUpload = text.SequenceEqual("- name: Upload memory diagnostics");
                uploads += inUpload ? 1 : 0;
            }
            else if (inUpload && text.SequenceEqual(MemoryDump.OutputDirectory + "/"))
            {
                uploadsNamingIt++;
            }
        }

        Assert.NotEqual(0, uploads);
        Assert.Equal(uploads, uploadsNamingIt);
    }
}
