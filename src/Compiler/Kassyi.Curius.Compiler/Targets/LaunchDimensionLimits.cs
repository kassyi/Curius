namespace Kassyi.Curius.Compiler.Targets;

/// <summary>
/// The launch dimension limits that every GPU enforces, for the diagnostic of a constant launch argument that is out of
/// range (CURI0130). The values are those of <c>Kassyi.Curius.Runtime.LaunchLimits</c>, which the generated launchers
/// check at run time; a test compares the two.
/// </summary>
internal static class LaunchDimensionLimits
{
    /// <summary>The number of launch dimensions: <c>gridDimX</c>, <c>gridDimY</c>, <c>gridDimZ</c>, <c>blockDimX</c>, <c>blockDimY</c>, <c>blockDimZ</c>.</summary>
    public const int Count = 6;

    /// <summary>The most threads in one block on every GPU.</summary>
    public const long MaxThreadsPerBlock = 1024;

    private const long MaxGridDimX = int.MaxValue;
    private const long MaxGridDimYZ = 65535;
    private const long MaxBlockDimXY = 1024;
    private const long MaxBlockDimZ = 64;

    /// <summary>The largest value of the launch dimension <paramref name="axis"/> (0 to 5, in the order above).</summary>
    public static long GetMax(int axis) => axis switch
    {
        0 => MaxGridDimX,
        1 or 2 => MaxGridDimYZ,
        3 or 4 => MaxBlockDimXY,
        _ => MaxBlockDimZ,
    };

    /// <summary>
    /// The reason a launch fails when the launch dimension <paramref name="axis"/> is <paramref name="value"/>, in the
    /// words of the run-time check, or <see langword="null"/> when the value is accepted.
    /// </summary>
    public static string? Describe(int axis, long value)
    {
        if (value == 0)
        {
            return "every launch dimension must be at least 1";
        }

        if (value <= GetMax(axis))
        {
            return null;
        }

        var coordinate = GetCoordinate(axis);
        return axis < 3
            ? $"a grid can have at most {GetMax(axis)} blocks in {coordinate}"
            : $"a block can have at most {GetMax(axis)} threads in {coordinate}";
    }

    private static char GetCoordinate(int axis) => (axis % 3) switch
    {
        0 => 'x',
        1 => 'y',
        _ => 'z',
    };
}
