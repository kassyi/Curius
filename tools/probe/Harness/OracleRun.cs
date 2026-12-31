#nullable enable
using System;
using System.Globalization;
using System.Text.Json;
using Kassyi.Curius.Core;

/// <summary>Runs the kernels as plain C# to get their expected results.</summary>
public static partial class Probe
{
    /// <summary>
    /// Runs the kernels from the index <c>args[0]</c> on twice, with the threads in both orders, and prints one JSON line
    /// for each: its result, or the reason why it has none. Two results that differ depend on a data race, which C# does
    /// not decide.
    /// </summary>
    public static int Run(string[] args)
    {
        for (int i = int.Parse(args[0], CultureInfo.InvariantCulture); i < s_entries.Count; i++)
        {
            var entry = s_entries[i];
            OracleBlock.Reason = null;
            OracleBlock.Launches = 0;
            string expected = Once(entry, isReverse: false);
            string reversed = Once(entry, isReverse: true);
            bool launched = OracleBlock.Launches > 0;
            string? reason = OracleBlock.Reason ??
                (!launched ? "no kernel was launched"
                : expected == reversed ? null
                : "the result depends on the order of the threads");
            Console.Out.WriteLine(JsonSerializer.Serialize(
                new { name = entry.Name, expected = reason is null ? expected : null, reason, launched }));
        }

        return 0;
    }

    private static string Once(Entry entry, bool isReverse)
    {
        OracleBlock.Reverse = isReverse;
        try
        {
            return entry.Run();
        }
        catch (Exception ex)
        {
            return Thrown(ex);
        }
    }
}
