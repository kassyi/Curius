using System;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>The scenarios of <see cref="LocalFunctionAheadKernels"/>; the native and managed classes share them.</summary>
internal static class LocalFunctionAheadScenarios
{
    public static void Run(Action<Action> run, Action<int[]> launch, int[] input, int[] expected)
    {
        int[] data = [.. input];

        run(() => launch(data));

        Assert.Equal(expected, data);
    }

    /// <summary>Runs a kernel that jumps over a statement when <c>data[0]</c> is 3 and checks both outcomes.</summary>
    public static void Jump(Action<Action> run, Action<int[]> launch, int first, int[] expected, int[] expectedWhenSkipped)
    {
        int[] data = [first, 0, 5, 7];

        run(() => launch(data));

        Assert.Equal(first == 3 ? expectedWhenSkipped : expected, data);
    }
}
