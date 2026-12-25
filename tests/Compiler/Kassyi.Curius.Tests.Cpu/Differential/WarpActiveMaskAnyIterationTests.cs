#nullable enable
using System.Collections.Generic;
using System.Linq;
using Kassyi.Curius.Compiler;
using Kassyi.Curius.Tests.Shared.Differential;
using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Cpu.Differential;

/// <summary>
/// <c>Warp.ActiveMask(ActiveMaskScope.AnyIteration)</c> on the CPU paths returns the value of <c>Warp.ActiveMask()</c>:
/// the marker is dropped, and in the stack forms the call of the collective takes no argument for it.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class WarpActiveMaskAnyIterationTests
{
    private const string KernelFile = "WarpActiveMaskAnyIterationKernels.cu.cs";

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_AnyIterationInLoop_EqualsTheDefaultOverloadOnEveryPath()
    {
        // Slot s: the lanes with (t & 3) >= s read it; every one of them holds the lanes that read it
        var expected = new uint[288];
        for (int s = 0; s < 4; s++)
        {
            var lanes = Enumerable.Range(0, 32).Where(t => (t & 3) >= s).Aggregate(0u, static (m, t) => m | 1u << t);
            for (int t = 0; t < 32; t++)
            {
                if ((t & 3) >= s)
                {
                    expected[t + 32 * s] = lanes;
                    expected[t + 128 + 32 * s] = lanes;
                }
            }
        }

        for (int t = 0; t < 32; t += 2)
        {
            expected[t + 256] = 0x55555555u;
        }

        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var output = new uint[288];
            path.Run(() => WarpActiveMaskAnyIterationKernels.LaunchAnyIterationInLoopKernel(output, blockDimX: 32));
            Assert.True(expected.SequenceEqual(output),
                $"{path.Name}: expected [{string.Join(",", expected.Select(static v => v.ToString("X8")))}], got " +
                $"[{string.Join(",", output.Select(static v => v.ToString("X8")))}]");
        }
    }

    // The managed stack form of the kernel compiles: the call of the collective takes the frame, the site and the place
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AnyIterationInManagedStackModel_BuildsWithoutTheMarkerArgument()
    {
        var generated = Generate("build_property.CuriusManagedBarrierModel");

        Assert.Contains(CuriusInternalNames.StackWarp.ActiveMask + "(", generated, StringComparison.Ordinal);
    }

    // The native stack form calls the prelude entry with its four arguments: the frame, the site, the place and the number of
    // iteration keys, which the call of the key writer inside the call gives. The
    // kernel reads it twice in its loop (the scoped overload and the default one) and the device function once, and
    // each of those places is called; the device function may be written more than once, so the calls are matched by
    // place, not counted. The definition of the entry in the shared prelude is left out
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AnyIterationInNativeStackModel_CallsThePreludeEntryWithFourArguments()
    {
        var generated = Generate("build_property.CuriusNativeBarrierModel");

        var calls = new List<(string Text, int Commas)>();
        for (var at = generated.IndexOf(Entry, StringComparison.Ordinal);
             at >= 0;
             at = generated.IndexOf(Entry, at + Entry.Length, StringComparison.Ordinal))
        {
            // The text is C++ in a string literal: the commas outside the quotes of the place separate the arguments
            var depth = 1;
            var commas = 0;
            var inQuotes = false;
            var i = at + Entry.Length;
            for (; depth > 0; i++)
            {
                var c = generated[i];
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (!inQuotes && c == '(')
                {
                    depth++;
                }
                else if (!inQuotes && c == ')')
                {
                    depth--;
                }
                else if (!inQuotes && depth == 1 && c == ',')
                {
                    commas++;
                }
            }

            calls.Add((generated[at..i], commas));
        }

        var described = string.Join("\n", calls.Select(static c => $"{c.Commas + 1} arguments: {c.Text}"));
        Assert.All(calls, call => Assert.True(call.Commas == 3, $"a call without four arguments: {call.Text}"));

        string[] expected = [$"{KernelFile}(17,34)", $"{KernelFile}(18,40)", $"{KernelFile}(28,46)"];
        var places = expected.Where(place => calls.Any(call => call.Text.Contains(place, StringComparison.Ordinal)));
        Assert.True(places.Count() == expected.Length, $"expected a call at each of {string.Join(", ", expected)}:\n{described}");
        Assert.All(calls, call => Assert.True(
            expected.Any(place => call.Text.Contains(place, StringComparison.Ordinal)),
            $"a call at another place:\n{described}"));
    }

    private const string Entry = CuriusInternalNames.StackWarp.ActiveMask + "(";

    // The text that the generator adds for the kernel file with the barrier model of the property set to Stack, without
    // the shared prelude, after checking that it holds no error
    private static string Generate(string property)
    {
        var path = RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Differential", KernelFile);
        var compilation = RoslynTestUtility.CreateCompilationAt(path, File.ReadAllText(path));

        var (driver, output, diagnostics) = GeneratorTestRunner.RunGenerator(
            compilation, "Cpu", new Dictionary<string, string> { [property] = "Stack" });

        var errors = diagnostics.Concat(output.GetDiagnostics())
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.True(errors.Length == 0, string.Join("\n", errors.Select(static d => d.ToString())));

        // The shared prelude defines the entries that the kernel calls; only the code of the kernel file is returned
        return string.Concat(driver.GetRunResult().GeneratedTrees
            .Where(static t => !t.FilePath.Contains("Prelude", StringComparison.Ordinal))
            .Select(static t => t.GetText().ToString()));
    }
}
