#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The levels of the inverse square root ladder that run on the host: every level and the trace equal the
/// <see cref="BigInteger"/> reference model that the kernel is checked against word by word, the check of the residual
/// reports what the check of the kernel does, and the top words of the operand give the leading bits and the seed of
/// the operand.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class InverseSqrtLadderHostLevelsTests
{
    /// <summary>The operand words <c>h</c> and margin words <c>m</c>: 2 to 40 and the sizes of the split.</summary>
    public static TheoryData<int, int> Shapes()
    {
        var data = new TheoryData<int, int>();
        foreach (var h in Enumerable.Range(2, 39))
        {
            foreach (var m in new[] { 0, 2, h / 2 }.Distinct())
            {
                data.Add(h, m);
            }
        }

        foreach (var h in new[] { 100, 250, 255, 256, 257, 300, 511, 512, 513, 700, 1100, 3000 })
        {
            data.Add(h, h / 2);
        }

        return data;
    }

    /// <summary>
    /// The operand words at which the split of the default ladder (<c>m = h / 2</c>, as <c>SqrtFloor</c> takes)
    /// changes: the host's levels, the levels of the whole ladder or the transform of its last level differ from those
    /// of the word below, and the word below the change; with 2, 3 and the sizes around 255, where the ladder has no
    /// level above 512 points left for the grid.
    /// </summary>
    internal static IReadOnlyList<int> SplitChangeSizes(int largest)
    {
        var sizes = new SortedSet<int> { 2, 3, 4, 253, 254, 255, 256, 257 };
        var previous = HostSplit(2);
        for (var h = 3; h <= largest; h++)
        {
            var current = HostSplit(h);
            if (current != previous)
            {
                sizes.Add(h - 1);
                sizes.Add(h);
            }

            previous = current;
        }

        return sizes.ToList();
    }

    // The host's levels, the level count and the transform length of the last level (the shape of the grid launch) of
    // the ladder of h words
    private static (int Host, int Levels, int LastLength) HostSplit(int operandWords)
    {
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, operandWords / 2);
        return (CooperativeMegaKernelLauncher.InverseSqrtLadderHostLevelCount(schedule), schedule.LevelCount,
            schedule.Levels[^1].Length);
    }

    /// <summary>The words of the top of <paramref name="operand"/> that a run to <paramref name="levelEnd"/>
    /// reads.</summary>
    internal static uint[] TopWords(BigInteger operand, int operandWords, InverseSqrtLadderSchedule schedule,
        int levelEnd)
    {
        // The deepest level's A_k is the widest: its AWords words, as a level reads no word below its AFirstWord
        var count = levelEnd == 0 ? 0 : Math.Min(operandWords, schedule.Levels[levelEnd - 1].AWords);
        return Words(operand >> (32 * (operandWords - count)), count);
    }

    private static uint[] Words(BigInteger value, int count)
    {
        var words = new uint[count];
        value.WriteLimbs(words);
        return words;
    }

    // The words of the trace that the model says: the seed, then the Y of every level up to levelEnd
    private static uint[] ModelTrace(InverseSqrtLadderReference.Trace model, BigInteger seed, int levelEnd)
    {
        var words = new List<uint>(Words(seed, 2));
        for (var i = 0; i < levelEnd; i++)
        {
            words.AddRange(Words(model.Levels[i].Y, model.Levels[i].Row.P));
        }

        return [.. words];
    }

    // Every level of the host run is the model's, whatever the level the run ends at: the Y of the last level, the
    // words of the seed and of every level in the trace, and no residual out of range for a seed inside the contract.
    // The top words are the ones the run needs, or the whole operand, which must give the same.
    // mutant: InverseSqrtLadderHostLevels.cs:Run
    //         `for (var i = 0; i < levelEnd; i++)` -> `for (var i = 0; i < levelEnd - 1; i++)` (the last level of the
    //         run is missing)
    // mutant: InverseSqrtLadderHostLevels.cs:Run
    //         `var aK = top >> (32 * (row.AFirstWord - topFirstWord));` -> `var aK = top >> (32 * row.AFirstWord);`
    //         (the whole operand is read: right only when the top words are the whole operand; the trimmed words give
    //         the A_k of another position)
    // mutant: InverseSqrtLadderHostLevels.cs:Run
    //         `+ ((y * d) >> row.DyShiftBits) - 1;` -> `+ ((y * d) >> row.DyShiftBits);` (every level one too high)
    // input: h = 2 .. 40 with the margins 0, 2 and h / 2, and h = 100 .. 3000 around the split; the operands of the
    //        reference model; the exact seed and the worst seed
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(Shapes))]
    public void Run_EveryLevelEnd_MatchesTheReferenceModel(int operandWords, int marginWords)
    {
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var random = new Random(9001 + 37 * operandWords + marginWords);
        var levelEnds = new[] { 0, 1, schedule.LevelCount / 2, schedule.LevelCount - 1, schedule.LevelCount }
            .Where(end => end >= 0).Distinct().ToArray();

        foreach (var (operandName, operand) in InverseSqrtLadderReference.Operands(operandWords, random).Take(14))
        {
            foreach (var (seedName, seed) in InverseSqrtLadderReference.Seeds(operand, operandWords)
                         .Where(s => s.Name is "exact" or "worst"))
            {
                var model = InverseSqrtLadderReference.Run(operand, schedule, seed);
                foreach (var levelEnd in levelEnds)
                {
                    var where = $"h={operandWords} m={marginWords} {operandName} seed {seedName} level end {levelEnd}";
                    var expectedY = levelEnd == 0 ? seed : model.Levels[levelEnd - 1].Y;
                    var expectedTrace = ModelTrace(model, seed, levelEnd);
                    foreach (var top in new[]
                             {
                                 TopWords(operand, operandWords, schedule, levelEnd),
                                 Words(operand, operandWords),
                             })
                    {
                        var trace = new uint[expectedTrace.Length];

                        var outcome = InverseSqrtLadderHostLevels.Run(schedule, seed, top, levelEnd, true, trace);

                        Assert.True(outcome.Y == expectedY, $"{where} ({top.Length} top words): Y differs");
                        Assert.False(
                            outcome.ResidualOutOfRange, $"{where}: a residual out of range inside the contract");
                        Assert.True(trace.AsSpan().SequenceEqual(expectedTrace), $"{where}: trace differs");
                    }
                }
            }
        }
    }

    // The words of the operand that a level reads are the words from its AFirstWord up: one word fewer than the deepest
    // level needs is refused, and no level to run needs none.
    // mutant: InverseSqrtLadderHostLevels.cs:Run
    //         `if (topFirstWord > levels[levelEnd - 1].AFirstWord)` -> `if (topFirstWord > levels[levelEnd -
    //         1].AFirstWord + 1)`
    //         (a run with a word too few reads the position below the words it has)
    // input: h = 12, m = 6, the run to the last level with the needed words and with one fewer
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Run_OneTopWordTooFew_IsRefused()
    {
        const int OperandWords = 12;
        var schedule = InverseSqrtLadderSchedule.Build(OperandWords, 6);
        var operand = (BigInteger.One << (32 * OperandWords)) - 7;
        var seed = InverseSqrtLadderReference.SeedTarget(operand, OperandWords);
        var needed = TopWords(operand, OperandWords, schedule, schedule.LevelCount);

        Assert.Throws<ArgumentException>(() => InverseSqrtLadderHostLevels.Run(
            schedule, seed, needed.AsSpan(1), schedule.LevelCount, false, []));
        Assert.Equal(needed.Length, InverseSqrtLadderHostLevels.TopWordCount(schedule, schedule.LevelCount));
        Assert.Equal(0, InverseSqrtLadderHostLevels.TopWordCount(schedule, 0));
        Assert.Equal(seed, InverseSqrtLadderHostLevels.Run(schedule, seed, [], 0, true, []).Y);
    }

    // A level count outside the ladder is refused instead of reading the table out of range.
    // mutant: InverseSqrtLadderHostLevels.cs:Run
    //         `ArgumentOutOfRangeException.ThrowIfGreaterThan(levelEnd, schedule.LevelCount);` removed
    // input: the level count plus one
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Run_MoreLevelsThanTheLadderHas_IsRefused()
    {
        var schedule = InverseSqrtLadderSchedule.Build(8, 4);
        var operand = (BigInteger.One << 256) - 1;

        Assert.Throws<ArgumentOutOfRangeException>(() => InverseSqrtLadderHostLevels.Run(
            schedule, 1, Words(operand, 8), schedule.LevelCount + 1, false, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => InverseSqrtLadderHostLevels.Run(
            schedule, 1, Words(operand, 8), -1, false, []));
    }

    // The residual check of the host reports exactly when the model's residual is negative or its D does not fit the
    // words with 22 bits to spare, at the distances from the contract bound where the kernel's check changes: a seed
    // 2^34 below passes, 2^39 passes the first level and breaks the second one, 2^40 and a seed above the target break
    // the first. A run that does not check reports nothing.
    // mutant: InverseSqrtLadderHostLevels.cs:IsOutOfRange
    //         `BigInteger.One << (32 * (row.AWords + row.Dw) + 6)` -> `BigInteger.One << (32 * (row.AWords + row.Dw) +
    //         5)`
    //         (D keeps 23 bits to spare: the seed 2^34 below reports)
    // mutant: InverseSqrtLadderHostLevels.cs:IsOutOfRange
    //         `residual.Sign < 0 ||` removed (a seed above the target is not reported)
    // mutant: InverseSqrtLadderHostLevels.cs:Run
    //         `if (checksResidual && IsOutOfRange(residual, row))` -> `if (IsOutOfRange(residual, row))` (a run that
    //         does not check reports)
    // input: h = 8, m = 4, X = 2^256 - 12345, the seeds Y*(2) + 2^34, Y*(2) - 2^40, - 2^39, - 2^38 and - 2^34 and the
    //        seeds between 2^30 and 2^44 below it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Run_SeedAroundTheContractBound_ReportsWhenTheModelsResidualIsOutOfRange()
    {
        const int OperandWords = 8;
        var schedule = InverseSqrtLadderSchedule.Build(OperandWords, 4);
        var operand = (BigInteger.One << (32 * OperandWords)) - 12345;
        var target = InverseSqrtLadderReference.SeedTarget(operand, OperandWords);
        var top = Words(operand, OperandWords);
        var seeds = new List<(string Name, BigInteger Seed)>
        {
            ("above by 2^34", target + (BigInteger.One << 34)),
            ("above by 1", target + 1),
            ("exact", target),
        };
        for (var bits = 30; bits <= 44; bits++)
        {
            seeds.Add(($"below by 2^{bits}", target - (BigInteger.One << bits)));
            seeds.Add(($"below by 3 * 2^{bits}", target - 3 * (BigInteger.One << bits)));
        }

        var reported = 0;
        foreach (var (name, seed) in seeds)
        {
            var model = InverseSqrtLadderReference.Run(operand, schedule, seed);
            var expected = model.Levels.Any(
                level => level.Residual.Sign < 0 || !InverseSqrtLadderReference.DFits(level));

            var checkedRun = InverseSqrtLadderHostLevels.Run(schedule, seed, top, schedule.LevelCount, true, []);
            var uncheckedRun = InverseSqrtLadderHostLevels.Run(schedule, seed, top, schedule.LevelCount, false, []);

            Assert.True(checkedRun.ResidualOutOfRange == expected, $"seed {name}: expected {expected}");
            Assert.False(uncheckedRun.ResidualOutOfRange, $"seed {name}: reported without the check");
            reported += expected ? 1 : 0;
        }

        // The sweep has both outcomes, so that a check that never reports (or always does) is not a pass
        Assert.InRange(reported, 1, seeds.Count - 1);
    }

    /// <summary>The operands of the leading bits: both bit lengths, the edge of the normalized range and its top
    /// words.</summary>
    private static List<(string Name, BigInteger Value)> LeadingBitsOperands(int operandWords, Random random)
    {
        var low = BigInteger.One << (32 * operandWords - 2);
        var high = BigInteger.One << (32 * operandWords);
        var lowWords = 32 * (operandWords - 1);
        var operands = new List<(string, BigInteger)>
        {
            ("all ones", high - 1),
            ("2^(32h-1)", high >> 1),
            ("2^(32h-1) - 1", (high >> 1) - 1),
            ("2^(32h-2), the lowest normalized", low),
            ("2^(32h-2) + 1", low + 1),
            ("2^(32h-2) - 1, one below", low - 1),
            ("top word 0x3FFFFFFF, ones below",
                (BigInteger)0x3FFFFFFF << lowWords | ((BigInteger.One << lowWords) - 1)),
            ("top word 0x40000000, zeros below", (BigInteger)0x40000000 << lowWords),
            ("top word 0x80000000, zeros below", (BigInteger)0x80000000 << lowWords),
            ("top word 1", (BigInteger)1 << lowWords),
            ("zero", BigInteger.Zero),
            ("one", BigInteger.One),
        };
        for (var i = 0; i < 6; i++)
        {
            operands.Add(("random normalized", InverseSqrtLadderReference.RandomBelow(random, low, high)));
            operands.Add(("random below the range", InverseSqrtLadderReference.RandomBelow(random, 0, low)));
        }

        return operands.Where(o => o.Item2 >= 0 && o.Item2 < high).ToList();
    }

    // The top words of the operand give what ReadLeadingBits gives on the device (bit length, and the 64 bits from the
    // highest set bit down, the lowest word below the top two feeding the window of an operand of 32h - 1 bits), when
    // the operand is normalized, and refuse every other. The oracle is the bit length and the shift of the whole value.
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryLeadingBitsOfNormalized
    //         `if (highest < 1u << 30)` -> `if (highest <= 1u << 30)` (the lowest normalized operand, whose top word is
    //         2^30, is refused)
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryLeadingBitsOfNormalized
    //         `leadingBits = (ulong)((top96 << leadingZeros) >> 32);` -> `leadingBits = (ulong)(top96 >> 32);` (an
    //         operand of 32h - 1 bits keeps its top bit at bit 62)
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryLeadingBitsOfNormalized
    //         `var third = topWords.Length >= 3 ? topWords[^3] : 0u;` -> `var third = 0u;` (the bit of the third word
    //         that an operand of 32h - 1 bits shifts into the window)
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryLeadingBitsOfNormalized
    //         `bitLength = 32 * operandWords - leadingZeros;` -> `bitLength = 32 * operandWords;`
    // input: h = 2, 3, 4, 5, 33; all ones, 2^(32h-1) and below, 2^(32h-2) and its neighbours, the top words 0x3FFFFFFF,
    //        0x40000000, 0x80000000 and 1, zero, one, random values of both ranges
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(33)]
    public void TryLeadingBitsOfNormalized_TopWords_MatchesTheBitLengthAndShiftOfTheValue(int operandWords)
    {
        var random = new Random(1301 + operandWords);
        var topCount = Math.Min(operandWords, 3);
        foreach (var (name, operand) in LeadingBitsOperands(operandWords, random))
        {
            var top = Words(operand >> (32 * (operandWords - topCount)), topCount);
            var normalized = operand >= BigInteger.One << (32 * operandWords - 2);

            var accepted = GpuBigIntDivRem.TryLeadingBitsOfNormalized(top, operandWords, out var bitLength,
                out var leadingBits);

            Assert.True(accepted == normalized, $"h={operandWords} {name}: normalized is {normalized}");
            if (!normalized)
            {
                continue;
            }

            var expectedBitLength = (int)operand.GetBitLength();
            var expectedLeading = expectedBitLength >= 64
                ? (ulong)(operand >> (expectedBitLength - 64))
                : (ulong)(operand << (64 - expectedBitLength));
            Assert.True(bitLength == expectedBitLength, $"h={operandWords} {name}: bit length {bitLength}");
            Assert.True(leadingBits == expectedLeading,
                $"h={operandWords} {name}: leading bits {leadingBits:X} not {expectedLeading:X}");
            Assert.Equal(
                InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords),
                GpuBigIntDivRem.InitialGuessSquareRootFromLeadingBits(bitLength, leadingBits, 16 * operandWords + 62));
        }
    }

    // The words of the top that the ladder reads are what the host levels need and at least the three of the leading
    // bits: for the default split the 9 levels of h = 5956 read 256 words, a ladder of 128 words 129, and 2 words 2.
    // mutant: CooperativeMegaKernelLauncher.cs:InverseSqrtLadderTopWordCount
    //         `return Math.Max(Math.Min(operandWords, 3), hostWords);` -> `return Math.Max(Math.Min(operandWords, 3),
    //         hostWords - 1);` (a word too few)
    // input: h = 2, 3, 128, 5956 and the host max length 0, where only the leading bits are read
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void InverseSqrtLadderTopWordCount_DefaultSplit_IsTheWordsOfTheDeepestHostLevel()
    {
        Assert.Equal(2, CooperativeMegaKernelLauncher.InverseSqrtLadderTopWordCount(2, 1));
        Assert.Equal(3, CooperativeMegaKernelLauncher.InverseSqrtLadderTopWordCount(3, 1));
        foreach (var (words, margin) in new[] { (128, 64), (5956, 2978) })
        {
            var schedule = InverseSqrtLadderSchedule.Build(words, margin);
            var hostLevels = CooperativeMegaKernelLauncher.InverseSqrtLadderHostLevelCount(schedule);
            var expected = Math.Min(words, schedule.Levels[hostLevels - 1].AWords);
            Assert.Equal(expected, CooperativeMegaKernelLauncher.InverseSqrtLadderTopWordCount(words, margin));
        }

        var previous = CooperativeMegaKernelLauncher.InverseSqrtLadderHostMaxLengthOverride;
        CooperativeMegaKernelLauncher.InverseSqrtLadderHostMaxLengthOverride = 0;
        try
        {
            Assert.Equal(3, CooperativeMegaKernelLauncher.InverseSqrtLadderTopWordCount(5956, 2978));
        }
        finally
        {
            CooperativeMegaKernelLauncher.InverseSqrtLadderHostMaxLengthOverride = previous;
        }
    }

    // The split of the default ladder: the levels of at most 512 points are the host's, in every ladder, and a ladder
    // of at most 255 words is all the host's. The length of exactly 512 points belongs to the host.
    // mutant: CooperativeMegaKernelLauncher.cs:CountLevelsUpTo
    //         `if (levels[i].Length > maxLength)` -> `if (levels[i].Length >= maxLength)` (the level of 512 points goes
    //         to the grid: the values are the same, only the count of the host's levels shows it)
    // input: h = 3000 (a level of exactly 512 points), 5956, 128 and 255 (all host), 2 (all host)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void InverseSqrtLadderHostLevelCount_DefaultSplit_TakesTheLevelsUpTo512Points()
    {
        foreach (var words in new[] { 2, 3, 4, 8, 128, 254, 255, 256, 600, 1000, 3000, 5956, 20000 })
        {
            var schedule = InverseSqrtLadderSchedule.Build(words, words / 2);
            var expected = schedule.Levels.ToArray().TakeWhile(level => level.Length <= 512).Count();

            var hostLevels = CooperativeMegaKernelLauncher.InverseSqrtLadderHostLevelCount(schedule);

            Assert.True(hostLevels == expected, $"h={words}: {hostLevels} host levels, not {expected}");
            Assert.True(
                schedule.Levels.ToArray().Skip(hostLevels).All(level => level.Length > 512),
                $"h={words}: a level of the grid has 512 points or fewer");
        }

        var schedule3000 = InverseSqrtLadderSchedule.Build(3000, 1500);
        var hostLevels3000 = CooperativeMegaKernelLauncher.InverseSqrtLadderHostLevelCount(schedule3000);
        Assert.True(
            schedule3000.Levels[hostLevels3000 - 1].Length == 512, "the last host level of h = 3000 has 512 points");
        Assert.Equal(9, CooperativeMegaKernelLauncher.InverseSqrtLadderHostLevelCount(
            InverseSqrtLadderSchedule.Build(5956, 2978)));
        var all = InverseSqrtLadderSchedule.Build(128, 64);
        Assert.Equal(all.LevelCount, CooperativeMegaKernelLauncher.InverseSqrtLadderHostLevelCount(all));
    }

    // The sweep: the host's run equals the model at every operand word count where the split changes and at every count
    // in 2 .. 1500 with seeded random operands, and for sizes up to 6000 where it changes, with the top words trimmed
    // to the ones the run needs. The boundary operands (all ones, powers of two, 2^k - 1, 2^k + 1, top word 1 or 2^30)
    // are among them.
    // input: seeded random and boundary operands of every h in 2 .. 1500, the split-change sizes up to 6000
    [Fact]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void Run_EverySizeAndSplitChange_MatchesTheReferenceModel()
    {
        var sizes = Enumerable.Range(2, 1499).Concat(SplitChangeSizes(6000)).Distinct().Order().ToArray();
        foreach (var operandWords in sizes)
        {
            var schedule = InverseSqrtLadderSchedule.Build(operandWords, operandWords / 2);
            var hostLevels = CooperativeMegaKernelLauncher.InverseSqrtLadderHostLevelCount(schedule);
            var random = new Random(77003 + operandWords);
            var operands = InverseSqrtLadderReference.Operands(operandWords, random);
            var low = BigInteger.One << (32 * operandWords - 2);
            var high = BigInteger.One << (32 * operandWords);
            for (var k = 1; k < 32 * operandWords - 2; k += 1 + k / 3)
            {
                operands.Add(($"2^({k}) + 2^(32h-2)", low + (BigInteger.One << k)));
                operands.Add(($"2^(32h) - 2^({k})", high - (BigInteger.One << k)));
            }

            foreach (var (operandName, operand) in operands)
            {
                var seed = InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords);
                var model = InverseSqrtLadderReference.Run(operand, schedule, seed);
                foreach (var levelEnd in new[] { hostLevels, schedule.LevelCount }.Distinct())
                {
                    var trace = new uint[2 + schedule.Levels.ToArray().Take(levelEnd).Sum(level => level.P)];

                    var outcome = InverseSqrtLadderHostLevels.Run(
                        schedule, seed, TopWords(operand, operandWords, schedule, levelEnd), levelEnd, true, trace);

                    var where = $"h={operandWords} {operandName} level end {levelEnd}";
                    Assert.True(
                        outcome.Y == (levelEnd == 0 ? seed : model.Levels[levelEnd - 1].Y), $"{where}: Y differs");
                    Assert.False(outcome.ResidualOutOfRange, $"{where}: a residual out of range");
                    Assert.True(
                        trace.AsSpan().SequenceEqual(ModelTrace(model, seed, levelEnd)), $"{where}: trace differs");
                    if (levelEnd == schedule.LevelCount)
                    {
                        Assert.True(outcome.Y >> schedule.OutShift == model.X, $"{where}: x differs");
                    }
                }
            }
        }
    }
}
