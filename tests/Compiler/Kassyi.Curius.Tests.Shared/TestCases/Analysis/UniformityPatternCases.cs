using Kassyi.Curius.Core;

namespace UniformityPatternCases;

public struct PatternHolder
{
    public int Value;
}

public struct PatternPair
{
    public int X;
    public int Y;

    // A property with a body: the value of a pattern that reads it does not come from the struct alone
    public int Sum => X + Y;
}

// Each kernel declares m with a pattern and reads it once. The Variant kernels test the thread index, the Uniform kernels a
// kernel argument. The forms are legal C#; kernels do not accept most of them (CURI0003), so the analysis is run on them
// directly, and the value m holds must follow what the pattern tests
public static class Patterns
{
    [GpuKernel]
    public static void DeclarationVariantKernel(int[] output, int n)
    {
        int v = ThreadIndex.X;
        bool seen = v is int m;
        output[0] = m + (seen ? 0 : 1);
    }

    [GpuKernel]
    public static void DeclarationUniformKernel(int[] output, int n)
    {
        int v = n;
        bool seen = v is int m;
        output[0] = m + (seen ? 0 : 1);
    }

    [GpuKernel]
    public static void VarVariantKernel(int[] output, int n)
    {
        int v = ThreadIndex.X;
        bool seen = v is var m;
        output[0] = m + (seen ? 0 : 1);
    }

    [GpuKernel]
    public static void VarUniformKernel(int[] output, int n)
    {
        int v = n;
        bool seen = v is var m;
        output[0] = m + (seen ? 0 : 1);
    }

    [GpuKernel]
    public static void PropertyVariantKernel(int[] output, int n)
    {
        int v = ThreadIndex.X;
        var h = new PatternHolder { Value = v };
        bool seen = h is { Value: var m };
        output[0] = m + (seen ? 0 : 1);
    }

    [GpuKernel]
    public static void PropertyUniformKernel(int[] output, int n)
    {
        var h = new PatternHolder { Value = n };
        bool seen = h is { Value: var m };
        output[0] = m + (seen ? 0 : 1);
    }

    [GpuKernel]
    public static void PositionalVariantKernel(int[] output, int n)
    {
        int v = ThreadIndex.X;
        bool seen = (v, 1) is (var m, _);
        output[0] = m + (seen ? 0 : 1);
    }

    [GpuKernel]
    public static void PositionalUniformKernel(int[] output, int n)
    {
        int v = n;
        bool seen = (v, 1) is (var m, _);
        output[0] = m + (seen ? 0 : 1);
    }

    [GpuKernel]
    public static void SwitchStatementVariantKernel(int[] output, int n)
    {
        int v = ThreadIndex.X;
        switch (v)
        {
            case int m:
                output[0] = m;
                break;
        }
    }

    [GpuKernel]
    public static void SwitchStatementUniformKernel(int[] output, int n)
    {
        int v = n;
        switch (v)
        {
            case int m:
                output[0] = m;
                break;
        }
    }

    [GpuKernel]
    public static void SwitchExpressionVariantKernel(int[] output, int n)
    {
        int v = ThreadIndex.X;
        output[0] = v switch { var m => m };
    }

    [GpuKernel]
    public static void SwitchExpressionUniformKernel(int[] output, int n)
    {
        int v = n;
        output[0] = v switch { var m => m };
    }

    // The property of PatternPair has a body that the pattern runs: m is thread-variant although the struct is uniform
    [GpuKernel]
    public static void PropertyWithBodyUniformKernel(int[] output, int n)
    {
        var pair = new PatternPair { X = n, Y = 1 };
        bool seen = pair is { Sum: var m };
        output[0] = m + (seen ? 0 : 1);
    }

    // The elements of a list are read from memory
    [GpuKernel]
    public static void ListUniformKernel(int[] output, int n)
    {
        if (output is [var m, ..])
        {
            output[0] = m;
        }
    }
}
