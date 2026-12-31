#nullable enable
using System;
using System.Collections.Generic;

/// <summary>What a probe case calls to register its kernels and to describe their results.</summary>
public static partial class Probe
{
    private const string Ok = "ok";
    private const string ThrowMark = "THROW ";

    private static readonly List<Entry> s_entries = [];

    /// <summary>Adds a kernel. Its expected result is the one of the kernel run as plain C#, when it has one.</summary>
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

    private static string Thrown(Exception ex) =>
        $"{ThrowMark}{ex.GetType().Name}: {ex.Message.Split('\n')[0].TrimEnd('\r')}";

    private sealed record Entry(string Name, Func<string> Run, bool IsCheck);
}
