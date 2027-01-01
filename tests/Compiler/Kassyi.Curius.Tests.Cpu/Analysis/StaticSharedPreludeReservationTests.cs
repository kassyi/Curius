#nullable enable
using System.Text.RegularExpressions;
using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Tests.Shared.Analysis;

/// <summary>
/// The <c>__shared__</c> variables that the CUDA prelude adds to a kernel (<see cref="StaticSharedMemoryAnalysis"/> keeps
/// a table of them, #695): a variable that the prelude gains and the table lacks would leave a kernel at the limit with a
/// ptxas error that Curius did not predict.
/// </summary>
[Category(TestCategory.Compiler)]
public class StaticSharedPreludeReservationTests
{
    // A __shared__ definition of the prelude's text: not the extern declaration of the dynamic buffer, nor the macro that
    // the CPU prelude defines away
#pragma warning disable RS0030 // Category 5: Parses C++ prelude source text which has no syntax tree
    private static readonly Regex s_declaration = new(
        @"^[ \t]*(?<type>(?:unsigned\s+)?[A-Za-z_][\w:<>]*)\s+(?<name>\w+)(?<array>\[[^\]]*\])?\s*;",
        RegexOptions.Compiled);
#pragma warning restore RS0030

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PreludeReservations_SharedVariablesOfTheCudaPrelude_AreAllInTheTable()
    {
        var found = ReadSharedVariables();

        var table = StaticSharedMemoryAnalysis.PreludeReservations
            .Select(static reservation => reservation.Name)
            .Order(StringComparer.Ordinal);
        Assert.Equal(table, found.Select(static variable => variable.Name).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PreludeReservations_CountedVariables_AreFourByteScalars()
    {
        var found = ReadSharedVariables();

        foreach (var reservation in StaticSharedMemoryAnalysis.PreludeReservations
                     .Where(static r => r.Condition != PreludeSharedCondition.NotCounted))
        {
            var variable = Assert.Single(found, v => v.Name == reservation.Name);
            Assert.Equal("unsigned int", variable.Type);
            Assert.False(variable.IsArray);
            Assert.Equal(4, reservation.Bytes);
        }
    }

    private static List<(string Name, string Type, bool IsArray)> ReadSharedVariables()
    {
        var resources = RepositoryPaths.Combine("src", "Compiler", "Kassyi.Curius.Compiler", "Resources");
        var variables = new List<(string, string, bool)>();
        foreach (var file in Directory.EnumerateFiles(resources, "*", SearchOption.AllDirectories)
                     .Where(static f => f.EndsWith(".cu", StringComparison.Ordinal) ||
                                        f.EndsWith(".cuh", StringComparison.Ordinal) ||
                                        f.EndsWith(".hpp", StringComparison.Ordinal)))
        {
            foreach (var line in File.ReadLines(file))
            {
                var trimmed = line.AsSpan().TrimStart();
                if (!trimmed.StartsWith("__shared__", StringComparison.Ordinal))
                {
                    continue;
                }

#pragma warning disable RS0030 // Category 5: Parses C++ prelude source text which has no syntax tree
                var match = s_declaration.Match(trimmed["__shared__".Length..].TrimStart().ToString());
#pragma warning restore RS0030
                if (match.Success)
                {
#pragma warning disable RS0030 // Category 5: the type is C++ prelude text, which has no syntax tree
                    variables.Add((match.Groups["name"].Value, match.Groups["type"].Value.Replace("  ", " "),
                        match.Groups["array"].Success));
#pragma warning restore RS0030
                }
            }
        }

        return variables;
    }
}
