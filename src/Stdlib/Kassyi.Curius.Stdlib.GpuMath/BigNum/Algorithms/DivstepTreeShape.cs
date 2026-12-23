using Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The shape of the device divstep tree of one block: <see cref="BlockSteps"/> divsteps split into subtrees of
/// <see cref="SubtreeSteps"/> steps (run on the host), whose matrices the device composes level by level.
/// </summary>
/// <param name="SubtreeSteps">The steps of one host subtree <c>S</c>, the entry width of level 0.</param>
/// <param name="BlockSteps">The steps of the block <c>T</c>, the entry width of the block matrix.</param>
/// <param name="TiledTopBits">The widest entries the tiled column-sum products serve; wider levels use the
/// number-theoretic transform.</param>
/// <remarks>
/// Level <c>l</c> holds entries of <c>W_l = S 2^l</c> bits plus a sign. Production: <c>(2^16, 2^24, 2^17)</c>.
/// </remarks>
internal readonly record struct DivstepTreeShape(int SubtreeSteps, int BlockSteps, int TiledTopBits)
{
    /// <summary>The least subtree: the host leaf works on 62-step chunks of 64-bit words.</summary>
    public const int MinSubtreeSteps = 64;

    /// <summary>The most subtrees per block.</summary>
    public const int MaxSubtrees = 256;

    /// <summary>The longest transform: the two-adicity of the three primes is 25.</summary>
    public const int MaxTransformLength = 1 << 25;

    /// <summary>Gets the levels <c>log2(T / S)</c>: segment shapes 0 .. <see cref="Levels"/>.</summary>
    public int Levels => BitOperations.Log2((uint)(BlockSteps / SubtreeSteps));

    /// <summary>Gets the entry width <c>W_l = S 2^l</c> of level <paramref name="level"/>.</summary>
    public int EntryBits(int level) => SubtreeSteps << level;

    /// <summary>Gets whether the products of level <paramref name="level"/> are tiled column sums.</summary>
    public bool IsTiled(int level) => EntryBits(level) <= TiledTopBits;

    /// <summary>
    /// Checks the shape, the transform length of every node level (<see cref="TransformLength"/>) and the scratch of
    /// every tiled level, before anything is allocated.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The shape breaks a rule of the tree, a node level has no
    /// transform length, or the scratch of a tiled level does not fit in an <see cref="int"/> count of words.</exception>
    public void Validate()
    {
        if (!IsPowerOfTwo(SubtreeSteps) || SubtreeSteps < MinSubtreeSteps)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SubtreeSteps), SubtreeSteps, $"The subtree steps must be a power of two of at least {MinSubtreeSteps}.");
        }

        if (!IsPowerOfTwo(BlockSteps) || BlockSteps / SubtreeSteps < 2 || BlockSteps / SubtreeSteps > MaxSubtrees)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BlockSteps), BlockSteps, $"The block steps must be a power of two, 2 to {MaxSubtrees} subtrees.");
        }

        if (!IsPowerOfTwo(TiledTopBits) || TiledTopBits < SubtreeSteps || TiledTopBits > BlockSteps / 2)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TiledTopBits), TiledTopBits, "The tiled top width must be a power of two in [S, T / 2].");
        }

        for (var level = 0; level < Levels; level++)
        {
            if (IsTiled(level))
            {
                DivstepTiledLevel.PartialWords(EntryBits(level) / 32);
            }
            else
            {
                TransformLength(EntryBits(level));
            }
        }
    }

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;

    /// <summary>
    /// The transform length <c>m(W)</c> of a node level of entry width <paramref name="entryBits"/>: the least power of
    /// two that holds the linear convolutions of both its apply and its compose.
    /// </summary>
    /// <remarks>
    /// An entry has <c>Le = ceil((W + 32) / 35)</c> limbs, the high half of a window <c>Lhi = ceil((2W - W') / 35)</c>
    /// with <c>W' = 1120 floor(W / 1120)</c>. The apply has <c>Le + Lhi - 1</c> coefficients, the compose
    /// <c>2 Le - 1</c>. A coefficient sums at most 4 products of limb pairs, <c>|c| &lt;= 4 Le (2^35 - 1)^2</c>, which
    /// must stay below <c>H = (P - 1) / 2</c>, <c>P</c> the product of the three primes.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="entryBits"/> is not a positive multiple of 32, the
    /// coefficient bound reaches <c>H</c>, or the length exceeds <c>2^25</c>.</exception>
    public static int TransformLength(int entryBits)
    {
        if (entryBits <= 0 || entryBits % 32 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(entryBits), entryBits, "The entry width must be a positive multiple of 32.");
        }

        long le = (entryBits + 32L + 34L) / 35L;
        long lowBits = 1120L * (entryBits / 1120);
        long lhi = ((2L * entryBits) - lowBits + 34L) / 35L;
        var limb = (UInt128)((1UL << 35) - 1);
        var bound = 4 * (UInt128)(ulong)le * limb * limb;
        var p = (UInt128)NttPrimeArithmetic.Prime1 * NttPrimeArithmetic.Prime2 * NttPrimeArithmetic.Prime3;
        if (bound >= (p - 1) / 2)
        {
            throw new ArgumentOutOfRangeException(
                nameof(entryBits), entryBits, "A coefficient of this width can reach (P - 1) / 2 of the three primes.");
        }

        var needed = le + Math.Max(le, lhi) - 1;
        long m = 2;
        while (m < needed)
        {
            m *= 2;
        }

        if (m > MaxTransformLength)
        {
            throw new ArgumentOutOfRangeException(nameof(entryBits), entryBits, "The transform would exceed 2^25 points.");
        }

        return (int)m;
    }
}
