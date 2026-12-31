#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;

/// <summary>Runs the kernels on the CPU paths.</summary>
public static partial class Probe
{
    /// <summary>Runs the kernels from the index <c>args[0]</c> on and prints one JSON line for each.</summary>
    public static int Run(string[] args)
    {
        // Without the library, a native launch runs the managed path and proves nothing
        bool hasNative = Directory.GetFiles(
            AppContext.BaseDirectory, "Kassyi.Curius.Kernels_*", SearchOption.AllDirectories).Length > 0;

        // The results of the kernels run as plain C# by threads; null when C# gives none
        string path = Environment.GetEnvironmentVariable("CURIUS_PROBE_EXPECTED")
            ?? throw new InvalidOperationException("Run this program through the probe tool.");
        var oracle = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(path)) ?? [];
        for (int i = int.Parse(args[0], CultureInfo.InvariantCulture); i < s_entries.Count; i++)
        {
            var entry = s_entries[i];
            string? expected = null;
            if (!entry.IsCheck && !oracle.TryGetValue(entry.Name, out expected))
            {
                // It calls more of Curius than that run knows, so only the runtime can run it as C#
                expected = Launch(entry, KernelExecution.CSharp, out bool isUnsupported);
                expected = isUnsupported ? null : expected;
            }

            string managed = Judge(entry, expected, Launch(entry, KernelExecution.Managed, out _));

            // The native path can end the process; the tool then reads this line
            Console.Error.WriteLine(
                "@managed " + JsonSerializer.Serialize(new { index = i, managed }));
            string? native = hasNative
                ? Judge(entry, expected, Launch(entry, KernelExecution.Default, out _))
                : null;
            Console.Out.WriteLine(JsonSerializer.Serialize(
                new { index = i, name = entry.Name, managed, native, expected, check = entry.IsCheck }));
        }

        return 0;
    }

    private static string Launch(Entry entry, KernelExecution execution, out bool isUnsupported)
    {
        // Seen when it is thrown: a case that catches it would otherwise return a wrong expected value
        bool isThrown = false;
        void OnThrow(object? sender, FirstChanceExceptionEventArgs e) =>
            isThrown |= e.Exception is CSharpExecutionUnsupportedException;
        AppDomain.CurrentDomain.FirstChanceException += OnThrow;
        try
        {
            using (GpuExecution.Use(execution))
            {
                return entry.Run();
            }
        }
        catch (Exception ex)
        {
            return Thrown(ex);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= OnThrow;
            isUnsupported = isThrown;
        }
    }

    // A checked entry gives its verdict itself; one without an expected value keeps its value
    private static string Judge(Entry entry, string? expected, string actual)
    {
        if (entry.IsCheck)
        {
            return actual;
        }

        if (expected is null)
        {
            return "? " + actual;
        }

        // The message of an exception differs between the paths, its type must not
        if (actual == expected || (IsThrow(actual) && IsThrow(expected) && TypeOf(actual) == TypeOf(expected)))
        {
            return Ok;
        }

        string[] got = actual.Split(',');
        string[] want = expected.Split(',');
        if (IsThrow(actual) || IsThrow(expected) || got.Length != want.Length)
        {
            return $"WRONG {actual} expected {expected}";
        }

        int first = 0;
        while (got[first] == want[first])
        {
            first++;
        }

        return $"WRONG [{first}]={got[first]} expected {want[first]}";
    }

    private static bool IsThrow(string text) => text.StartsWith(ThrowMark, StringComparison.Ordinal);

    private static string TypeOf(string text) => text.Split(':')[0];
}
