#nullable enable
#pragma warning disable RS0030, SA1611, SA1615, SA1618 // One file goes into each case and into the tests of the tool, not into a product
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

    /// <summary>
    /// Returns the values separated by commas. A struct without a text of its own, which would hide a wrong value, is an
    /// error of the C# compiler: give its fields.
    /// </summary>
    public static string Text<T>(T[] values)
        where T : IFormattable => string.Join(',', values);

    /// <inheritdoc cref="Text{T}(T[])"/>
    public static string Text(bool[] values) => string.Join(',', values);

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

    /// <summary>
    /// Returns the verdict on a result: a checked entry gives it itself, and a result without an expected one stays as
    /// it is, after a question mark.
    /// </summary>
    internal static string Judge(bool isCheck, string? expected, string actual)
    {
        if (isCheck)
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

    private static string Thrown(Exception ex) =>
        $"{ThrowMark}{ex.GetType().Name}: {ex.Message.Split('\n')[0].TrimEnd('\r')}";

    private sealed record Entry(string Name, Func<string> Run, bool IsCheck);
}
