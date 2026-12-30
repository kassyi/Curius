namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>A pair of value sets that no cell of a table holds together.</summary>
/// <param name="Left">The first axis.</param>
/// <param name="IsLeft">Whether a value of the first axis is in the pair.</param>
/// <param name="Right">The second axis.</param>
/// <param name="IsRight">Whether a value of the second axis is in the pair.</param>
/// <param name="Reason">Why the pair is left out; the report prints it.</param>
/// <param name="IsWritable">Whether the pair is valid C# that the compiler refuses or fails to build. The table leaves it
/// out, since such a cell hides its other pairs; <c>matrix-pinned.yml</c> lists it, so that a change shows.</param>
internal sealed record MatrixConstraint(
    MatrixAxisId Left,
    Func<string, bool> IsLeft,
    MatrixAxisId Right,
    Func<string, bool> IsRight,
    string Reason,
    bool IsWritable = false)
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

/// <summary>The pairs of axis values that the tables do not combine, each with its reason. A pair is never dropped
/// anywhere else, and the report counts the pairs of each reason.</summary>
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
            MatrixAxisId.Form,
            static form => form == MatrixAxes.RefAndValue,
            MatrixAxisId.First,
            static first => first != MatrixAxes.Read,
            "the form passes x itself by value"),
        new(
            MatrixAxisId.Form,
            static form => form == MatrixAxes.RefAndValue,
            MatrixAxisId.Later,
            static later => later != MatrixAxes.RefArgument,
            "the form passes x by reference"),
        new(
            MatrixAxisId.Form,
            static form => form == MatrixAxes.RefAndValue,
            MatrixAxisId.Split,
            static split => split == MatrixAxes.ShuffleValue,
            "the call of the form has no value to shuffle"),
        new(
            MatrixAxisId.Form,
            static form => form == MatrixAxes.RefAndValue,
            MatrixAxisId.Parens,
            static parens => parens == MatrixAxes.Yes,
            "the call is the whole right side of the form"),
        new(
            MatrixAxisId.Later,
            static later => later == MatrixAxes.MoveIndex,
            MatrixAxisId.Place,
            static place => !MatrixPlaces.Find(place).IsIndexed,
            "the place has no index to change"),
        new(
            MatrixAxisId.Later,
            static later => later == MatrixAxes.MutatingGetter,
            MatrixAxisId.Place,
            static place => place == MatrixAxes.FixedBuffer,
            "C# allows only primitive types in a fixed-size buffer, not a struct with a getter"),
        new(
            MatrixAxisId.Later,
            static later => later == MatrixAxes.ThisMethod,
            MatrixAxisId.Place,
            static place => !MatrixPlaces.Find(place).IsReachedByMethods,
            "no method of a struct reaches the place"),
        new(
            MatrixAxisId.Place,
            static place => place == MatrixAxes.ForeachVariableField,
            MatrixAxisId.Later,
            static later => later != MatrixAxes.MutatingGetter,
            "C# does not allow a write to a foreach variable"),
        new(
            MatrixAxisId.Place,
            static place => place == MatrixAxes.ForeachVariableField,
            MatrixAxisId.First,
            static first => first == MatrixAxes.Increment,
            "C# does not allow a write to a foreach variable"),
        new(
            MatrixAxisId.Place,
            static place => place == MatrixAxes.ForeachVariableField,
            MatrixAxisId.Form,
            static form => form == MatrixAxes.Compound,
            "C# does not allow a write to a foreach variable"),
        new(
            MatrixAxisId.Place,
            static place => MatrixPlaces.Find(place).IsReachedByMethods,
            MatrixAxisId.Split,
            static split => SplitsOperand(split),
            "a split point in a method of a struct is refused by definition (CURI0066)"),
        new(
            MatrixAxisId.Surround,
            static surround => surround == MatrixAxes.ForeachSource,
            MatrixAxisId.Place,
            static place => !MatrixPlaces.Find(place).CanEnumerate,
            "foreach cannot go through the place"),
        new(
            MatrixAxisId.Place,
            static place => place == MatrixAxes.InitReadonlyField,
            MatrixAxisId.Split,
            static split => SplitsOperand(split),
            "the compiler refuses a split point there",
            IsWritable: true),
        new(
            MatrixAxisId.Form,
            static form => form is MatrixAxes.Coalesce or MatrixAxes.ConditionalAccess,
            MatrixAxisId.Split,
            static split => SplitsOperand(split),
            "the compiler refuses a split point there",
            IsWritable: true),
        new(
            MatrixAxisId.Surround,
            static surround => surround is MatrixAxes.UsingStatement or MatrixAxes.UsingDeclaration,
            MatrixAxisId.Split,
            static split => SplitsOperand(split),
            "the compiler refuses a split point there",
            IsWritable: true),
        new(
            MatrixAxisId.Later,
            static later => later == MatrixAxes.CheckedTarget,
            MatrixAxisId.Place,
            static place => place is "array" or "span" or "pointer" or MatrixAxes.FixedBuffer or "held-inline-array" or
                "ref-local" or "this-field" or "ref-property",
            "the generated C# assigns to checked(x), which does not build",
            IsWritable: true),
        new(
            MatrixAxisId.Later,
            static later => later == MatrixAxes.ExtensionBlock,
            MatrixAxisId.Place,
            static place => true,
            "the declaration of an extension block breaks the managed build of its whole batch",
            IsWritable: true),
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

    /// <summary>Returns the first constraint that <paramref name="cell"/> breaks and that makes it unwritable, or
    /// <see langword="null"/>.</summary>
    internal static MatrixConstraint? Find(int[] cell)
    {
        foreach (var constraint in All)
        {
            int left = (int)constraint.Left;
            int right = (int)constraint.Right;
            if (!constraint.IsWritable && constraint.Excludes(left, cell[left], right, cell[right]))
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

    // Whether the split point stands inside the later operand
    private static bool SplitsOperand(string split) =>
        split is MatrixAxes.ShuffleValue or MatrixAxes.BarrierBefore or MatrixAxes.ShuffleAfter;
}
