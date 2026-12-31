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

        // The results of the kernels run as plain C#; a kernel that C# gives none is not in it
        string path = Environment.GetEnvironmentVariable("CURIUS_PROBE_EXPECTED")
            ?? throw new InvalidOperationException("Run this program through the probe tool.");
        var oracle = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [];
        for (int i = int.Parse(args[0], CultureInfo.InvariantCulture); i < s_entries.Count; i++)
        {
            var entry = s_entries[i];
            string? expected = entry.IsCheck ? null : oracle.GetValueOrDefault(entry.Name);
            string managed = Launch(entry, KernelExecution.Managed, out bool isRace);
            string? reason = null;
            if (isRace && expected is not null)
            {
                // Both orders of the C# run gave the same value by chance
                (expected, reason) = (null, "(the managed path reports a data race)");
            }

            managed = Judge(entry.IsCheck, expected, managed);

            // The native path can end the process; the tool then reads this line
            Console.Error.WriteLine(
                "@managed " + JsonSerializer.Serialize(new { name = entry.Name, managed }));
            string? native = hasNative
                ? Judge(entry.IsCheck, expected, Launch(entry, KernelExecution.Default, out _))
                : null;
            Console.Out.WriteLine(JsonSerializer.Serialize(
                new { index = i, name = entry.Name, managed, native, expected, reason }));
        }

        return 0;
    }

    private static string Launch(Entry entry, KernelExecution execution, out bool isRace)
    {
        // Seen when it is thrown: a case that catches it would otherwise hide it
        bool isThrown = false;
        void OnThrow(object? sender, FirstChanceExceptionEventArgs e) =>
            isThrown |= e.Exception is GpuDataRaceException;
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
            isRace = isThrown;
        }
    }
}
