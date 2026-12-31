using System.Numerics;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>Finds rows of a covering array: one value per axis, without a pair of values that cannot stand together and
/// without a forbidden combination.</summary>
internal sealed class CoveringRowSearch
{
    // Values tried before a search gives up. Pairs that exclude each other are propagated, so a search that ends takes
    // a few hundred; only many forbidden combinations could make one take exponential time
    private const int MaxSteps = 20_000;

    // [axis][value][other axis]: the values of the other axis that can stand beside the value, one bit each
    private readonly ulong[][][] _compatible;
    private readonly ulong[] _all;
    private readonly FuzzRandom _random;

    /// <summary>Prepares the search.</summary>
    /// <param name="axisSizes">The number of values of each axis, at most 64.</param>
    /// <param name="areCompatible">Whether two values (axis, value, axis, value) can stand in one row.</param>
    /// <param name="random">The source of the choices.</param>
    internal CoveringRowSearch(
        IReadOnlyList<int> axisSizes,
        Func<int, int, int, int, bool> areCompatible,
        FuzzRandom random)
    {
        _random = random;
        _all = new ulong[axisSizes.Count];
        _compatible = new ulong[axisSizes.Count][][];
        for (int axis = 0; axis < axisSizes.Count; axis++)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(axisSizes[axis], 64, nameof(axisSizes));
            _all[axis] = ulong.MaxValue >> (64 - axisSizes[axis]);
            _compatible[axis] = new ulong[axisSizes[axis]][];
            for (int value = 0; value < axisSizes[axis]; value++)
            {
                ulong[] beside = new ulong[axisSizes.Count];
                for (int other = 0; other < axisSizes.Count; other++)
                {
                    for (int otherValue = 0; otherValue < axisSizes[other]; otherValue++)
                    {
                        bool fits = other == axis ? otherValue == value : areCompatible(axis, value, other, otherValue);
                        beside[other] |= fits ? 1UL << otherValue : 0;
                    }
                }

                _compatible[axis][value] = beside;
            }
        }
    }

    /// <summary>Whether the last <see cref="Find"/> gave up, so that a row may exist although it returned none.</summary>
    internal bool GaveUp { get; private set; }

    /// <summary>Returns the choices of a row in which every axis is free.</summary>
    internal ulong[] AnyRow() => (ulong[])_all.Clone();

    /// <summary>Returns the choices of <paramref name="row"/>, in which -1 marks a free axis.</summary>
    internal ulong[] ChoicesOf(int[] row)
    {
        ulong[] choices = AnyRow();
        for (int axis = 0; axis < row.Length; axis++)
        {
            choices[axis] = row[axis] < 0 ? choices[axis] : 1UL << row[axis];
        }

        return choices;
    }

    /// <summary>
    /// Returns a random row whose value on each axis is one of <paramref name="choices"/> (one bit per value), or
    /// <see langword="null"/> when there is none or the search gives up.
    /// </summary>
    internal int[]? Find(ulong[] choices, IReadOnlyList<IReadOnlyList<(int Axis, int Value)>> forbidden)
    {
        int[] row = new int[choices.Length];
        Array.Fill(row, -1);
        int steps = 0;
        bool isFound = Fill(choices);
        GaveUp = !isFound && steps >= MaxSteps;
        return isFound ? row : null;

        bool Fill(ulong[] open)
        {
            int axis = NextAxis(row, open);
            if (axis < 0)
            {
                return true;
            }

            for (ulong left = open[axis]; left != 0 && steps < MaxSteps; steps++)
            {
                int value = PickBit(left);
                left &= ~(1UL << value);
                row[axis] = value;
                ulong[] next = new ulong[open.Length];
                bool isDead = false;
                for (int other = 0; other < open.Length; other++)
                {
                    next[other] = open[other] & _compatible[axis][value][other];
                    isDead |= next[other] == 0;
                }

                if (!isDead && !HoldsAny(row, forbidden) && Fill(next))
                {
                    return true;
                }
            }

            row[axis] = -1;
            return false;
        }
    }

    /// <summary>Whether <paramref name="row"/> holds every value of <paramref name="combination"/>.</summary>
    internal static bool Holds(int[] row, IReadOnlyList<(int Axis, int Value)> combination)
    {
        foreach (var (axis, value) in combination)
        {
            if (row[axis] != value)
            {
                return false;
            }
        }

        return true;
    }

    private static bool HoldsAny(int[] row, IReadOnlyList<IReadOnlyList<(int Axis, int Value)>> combinations)
    {
        foreach (var combination in combinations)
        {
            if (Holds(row, combination))
            {
                return true;
            }
        }

        return false;
    }

    // An axis with one value left first, since it decides what the others can be; else any free axis
    private int NextAxis(int[] row, ulong[] open)
    {
        int free = 0;
        for (int axis = 0; axis < row.Length; axis++)
        {
            if (row[axis] < 0)
            {
                if (BitOperations.PopCount(open[axis]) == 1)
                {
                    return axis;
                }

                free++;
            }
        }

        int skip = free == 0 ? 0 : _random.NextBelow(free);
        for (int axis = 0; axis < row.Length; axis++)
        {
            if (row[axis] < 0 && skip-- == 0)
            {
                return axis;
            }
        }

        return -1;
    }

    private int PickBit(ulong bits)
    {
        for (int skip = _random.NextBelow(BitOperations.PopCount(bits)); skip > 0; skip--)
        {
            bits &= bits - 1;
        }

        return BitOperations.TrailingZeroCount(bits);
    }
}
