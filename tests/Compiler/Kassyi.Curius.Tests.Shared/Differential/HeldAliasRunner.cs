#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>Runs a launch over an array that several arguments hold and compares the whole array on every path.</summary>
internal static class HeldAliasRunner
{
    /// <summary>A launch over <paramref name="bags"/> that writes what the kernel read into <paramref name="observed"/>.</summary>
    internal delegate void BagLaunch(HeldRefBag[] bags, int[] observed);

    /// <summary>
    /// Runs <paramref name="launch"/> on every path over the tags 1, 2, 3, 4 and the data 0, 1, 2, 3 and reports every
    /// path that differs.
    /// </summary>
    internal static void RunBags(BagLaunch launch, int[] observed, int[] tags, int[] data) =>
        Run($"{Join(tags)}|{Join(data)}", observed, seen =>
        {
            var bags = NewBags();
            launch(bags, seen);
            return $"{Join(bags.Select(static b => b.Tag))}|{Join(bags.Select(static b => b.Data[0]))}";
        });

    /// <summary>
    /// Runs <paramref name="launch"/>, which returns what the caller has afterwards, on every path and reports every path
    /// whose result is not <paramref name="after"/> or whose kernel did not observe <paramref name="observed"/>.
    /// </summary>
    internal static void Run(string after, int[] observed, Func<int[], string> launch)
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        var expected = $"{Join(observed)}|{after}";
        var failures = new List<string>();
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var seen = new int[observed.Length];
            var result = "";
            path.Run(() => result = launch(seen));
            var actual = $"{Join(seen)}|{result}";
            if (actual != expected)
            {
                failures.Add($"{path.Name}: {actual}, expected {expected}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    internal static HeldRefBag[] NewBags() =>
        Enumerable.Range(0, 4).Select(static i => new HeldRefBag { Data = [i], Tag = i + 1 }).ToArray();

    internal static string Join(IEnumerable<int> values) => string.Join(",", values);
}
