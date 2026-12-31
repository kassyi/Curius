namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>A pair of value sets that no cell can hold together.</summary>
/// <param name="Left">The first axis.</param>
/// <param name="IsLeft">Whether a value of the first axis is in the pair.</param>
/// <param name="Right">The second axis.</param>
/// <param name="IsRight">Whether a value of the second axis is in the pair.</param>
/// <param name="Reason">Why the pair cannot be built; the report prints it.</param>
internal sealed record MatrixConstraint(
    MatrixAxisId Left,
    Func<string, bool> IsLeft,
    MatrixAxisId Right,
    Func<string, bool> IsRight,
    string Reason)
{
    /// <summary>Whether the pair (<paramref name="axisA"/>, <paramref name="valueA"/>), (<paramref name="axisB"/>,
    /// <paramref name="valueB"/>), in either order, is excluded.</summary>
    internal bool Excludes(int axisA, int valueA, int axisB, int valueB) =>
        Covers(axisA, valueA, axisB, valueB) || Covers(axisB, valueB, axisA, valueA);

    private bool Covers(int left, int leftValue, int right, int rightValue) =>
        left == (int)Left && right == (int)Right &&
        IsLeft(MatrixAxes.All[left].Values[leftValue]) &&
        IsRight(MatrixAxes.All[right].Values[rightValue]);
}

/// <summary>The pairs of axis values that cannot be combined, each with its reason. A pair is never dropped anywhere
/// else, and the report counts the pairs of each reason.</summary>
internal static class MatrixConstraints
{
    /// <summary>The constraints.</summary>
    internal static IReadOnlyList<MatrixConstraint> All { get; } =
    [
        new(
            MatrixAxisId.Form,
            static form => form == MatrixAxes.Compound,
            MatrixAxisId.First,
            static first => first != MatrixAxes.Read,
            "a compound assignment reads x as its own left side"),
        new(
            MatrixAxisId.Later,
            static later => later == MatrixAxes.MoveIndex,
            MatrixAxisId.Place,
            static place => !IsIndexed(place),
            "the place has no index to change"),
        new(
            MatrixAxisId.Later,
            static later => later == MatrixAxes.MutatingGetter,
            MatrixAxisId.Place,
            static place => place == MatrixAxes.FixedBuffer,
            "C# allows only primitive types in a fixed-size buffer, not a struct with a getter"),
    ];

    /// <summary>Whether two values of different axes can stand in one cell.</summary>
    internal static bool AreCompatible(int axisA, int valueA, int axisB, int valueB)
    {
        foreach (var constraint in All)
        {
            if (constraint.Excludes(axisA, valueA, axisB, valueB))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns the first constraint that <paramref name="cell"/> breaks, or <see langword="null"/>.</summary>
    internal static MatrixConstraint? Find(int[] cell)
    {
        foreach (var constraint in All)
        {
            int left = (int)constraint.Left;
            int right = (int)constraint.Right;
            if (constraint.Excludes(left, cell[left], right, cell[right]))
            {
                return constraint;
            }
        }

        return null;
    }

    /// <summary>Returns the number of value pairs that <paramref name="constraint"/> excludes.</summary>
    internal static int CountPairs(MatrixConstraint constraint)
    {
        int count = 0;
        for (int left = 0; left < MatrixAxes.All[(int)constraint.Left].Values.Count; left++)
        {
            for (int right = 0; right < MatrixAxes.All[(int)constraint.Right].Values.Count; right++)
            {
                count += constraint.Excludes((int)constraint.Left, left, (int)constraint.Right, right) ? 1 : 0;
            }
        }

        return count;
    }

    private static bool IsIndexed(string placeName)
    {
        foreach (var place in MatrixAxes.Places)
        {
            if (string.Equals(place.Name, placeName, StringComparison.Ordinal))
            {
                return place.IsIndexed;
            }
        }

        throw new ArgumentException($"There is no place '{placeName}'.", nameof(placeName));
    }
}
