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
    public void OutputDirectory_EveryCiJobThatRunsTests_UploadsIt()
    {
        var testingJobs = new List<string>();
        var uploadingJobs = new HashSet<string>(StringComparer.Ordinal);
        var job = "";
        var inUpload = false;
        foreach (string line in File.ReadLines(RepositoryPaths.Combine(".github", "workflows", "gpu-tests.yml")))
        {
            ReadOnlySpan<char> text = line.AsSpan().Trim();
            // A job is a key indented by two spaces
            if (line.Length > 2 && line.StartsWith("  ", StringComparison.Ordinal) && char.IsAsciiLetter(line[2])
                && text.EndsWith(":", StringComparison.Ordinal))
            {
                job = text.ToString();
                inUpload = false;
            }
            else if (text.StartsWith("- ", StringComparison.Ordinal))
            {
                inUpload = false;
            }

            if (text.StartsWith("dotnet test ", StringComparison.Ordinal) && !testingJobs.Contains(job))
            {
                testingJobs.Add(job);
            }
            else if (text.Contains("uses: actions/upload-artifact@", StringComparison.Ordinal))
            {
                inUpload = true;
            }
            else if (inUpload && text.TrimEnd('/').SequenceEqual(MemoryDump.OutputDirectory))
            {
                uploadingJobs.Add(job);
            }
        }

        Assert.NotEmpty(testingJobs);
        Assert.All(testingJobs, name => Assert.Contains(name, uploadingJobs));
    }
}
