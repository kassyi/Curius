#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;

/// <summary>What a probe case calls to register its kernels and to describe their results.</summary>
public static class Probe
{
    private const string Ok = "ok";
    private const string ThrowMark = "THROW ";

    private static readonly List<Entry> s_entries = [];

    /// <summary>Adds a kernel. Its expected result is the one of the kernel run as plain C#.</summary>
    /// <param name="name">The name in the result table.</param>
    /// <param name="run">Launches the kernel and returns its result as text (<see cref="Text{T}"/>).</param>
    public static void Add(string name, Func<string> run) => s_entries.Add(new Entry(name, run, IsCheck: false));

    /// <summary>Adds a kernel whose expected result is written by hand.</summary>
    /// <param name="name">The name in the result table.</param>
    /// <param name="run">Launches the kernel and returns the verdict (<see cref="Compare{T}"/>).</param>
    public static void Check(string name, Func<string> run) => s_entries.Add(new Entry(name, run, IsCheck: true));

    /// <summary>Returns the values separated by commas.</summary>
    public static string Text<T>(T[] values) => string.Join(',', values);

    /// <summary>Compares each value with the expected one; returns <c>ok</c> or the first difference.</summary>
    public static string Compare<T>(T[] actual, Func<int, T> expected)
    {
        int wrong = 0;
        string first = string.Empty;
        for (int i = 0; i < actual.Length; i++)
        {
            T want = expected(i);
            if (!Equals(actual[i], want) && wrong++ == 0)
            {
                first = $"[{i}]={actual[i]} expected {want}";
            }
        }

        return wrong == 0 ? Ok : $"WRONG {wrong}/{actual.Length}: {first}";
    }

    /// <summary>Runs the kernels from the index <c>args[0]</c> on and prints one JSON line for each.</summary>
    public static int Run(string[] args)
    {
        // Without the library, a native launch runs the managed path and proves nothing
        bool hasNative = Directory.GetFiles(
            AppContext.BaseDirectory, "Kassyi.Curius.Kernels_*", SearchOption.AllDirectories).Length > 0;
        for (int i = int.Parse(args[0], CultureInfo.InvariantCulture); i < s_entries.Count; i++)
        {
            var entry = s_entries[i];
            string? expected = null;
            if (!entry.IsCheck)
            {
                expected = Launch(entry, KernelExecution.CSharp, out bool unsupported);
                expected = unsupported ? null : expected;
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

    private static string Launch(Entry entry, KernelExecution execution, out bool unsupported)
    {
        unsupported = false;
        try
        {
            using (GpuExecution.Use(execution))
            {
                return entry.Run();
            }
        }
        catch (Exception ex)
        {
            unsupported = ex is CSharpExecutionUnsupportedException;
            return $"{ThrowMark}{ex.GetType().Name}: {ex.Message.Split('\n')[0].TrimEnd('\r')}";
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

    private sealed record Entry(string Name, Func<string> Run, bool IsCheck);
}
