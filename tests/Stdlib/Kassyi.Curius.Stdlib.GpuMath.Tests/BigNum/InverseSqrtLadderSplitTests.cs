#nullable enable
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;
using static Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.InverseSqrtLadderTestSupport;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The ladder with its first levels on the host: the result and the trace do not depend on where the levels are split
/// between the host, the launch of one block and the launch of the grid, the default split puts the levels where the
/// design says, and a ladder that ends on the host launches nothing.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
public class InverseSqrtLadderSplitTests
{
    /// <summary>
    /// The operand words <c>h</c> of the split checks, with the margin <c>h / 2</c> of <c>SqrtFloor</c>: the sizes
    /// around the levels' break points (255 to 257 words, 511 to 513, 1022 to 1024) and the sizes of the design (1000,
    /// 3000 and 5956 words).
    /// </summary>
    public static TheoryData<int> SplitShapes()
    {
        var data = new TheoryData<int>();
        foreach (var words in new[]
                 {
                     2, 3, 4, 8, 16, 33, 64, 100, 128, 200, 249, 250, 251, 255, 256, 257, 300, 500, 511, 512, 513, 700,
                     1000, 1022, 1023, 1024, 1100, 2046, 3000, 5956,
                 })
        {
            data.Add(words);
        }

        return data;
    }

    // Runs the approximate inverse square root of the ladder under the given split and returns the result with the
    // words of the trace; the split is the default one when both lengths are null
    private (BigInteger X, BigInteger Trace) RunLadder(GpuWorkspace workspace, BigInteger operand, int operandWords,
        int marginWords, int traceWords, int? hostMaxLength, int? singleBlockLength)
    {
        using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
        using var result = new GpuBigUInt(workspace, operandWords + marginWords);
        using var trace = GpuBigUInt.FromBigInteger(workspace, AllOnes(traceWords + 4), traceWords + 4);
        using (new LadderOverrides(2, singleBlockLength, check: true, trace, hostMaxLength))
        {
            GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, result, marginWords);
        }

        // Reading the result throws if a check of a level reported
        return (result.ToBigInteger(), trace.ToBigInteger());
    }

    // The ladder from the real seed of SqrtFloor, under every split of the levels between the host, the block and the
    // grid, and under the default split: the result and the Y of every level in the trace are the model's, word by
    // word, the words after the trace are untouched, and the launches are the ones the split says (none for a ladder
    // that ends on the host). The Y of the first level after the host's reads the host's last Y in the buffer of its
    // parity, so every parity of the host's level count is run.
    // mutant: InverseSqrtLadderLauncher.cs:UploadFirstY
    //         `var yBuffer = (plan.HostLevels & 1) == 0 ? scratch.YEven : scratch.YOdd;` -> `? scratch.YOdd :
    //         scratch.YEven` (the host's Y goes to the buffer the next level does not read)
    // mutant: InverseSqrtLadderLauncher.cs:LaunchLevels
    //         `ctx.Dimensions.LadderTraceOffset = plan.SingleBlockTraceOffset;` -> `plan.SingleBlockTraceOffset + 1`
    //         (the launch of one block writes its levels one word late)
    // mutant: InverseSqrtLadderLauncher.cs:LaunchLevels
    //         `ctx.Dimensions.LadderFirstLevel = plan.HostLevels;` -> `plan.HostLevels - 1` (a level runs twice)
    // mutant: InverseSqrtLadderLauncher.cs:RunOnHost
    //         `y >> plan.Schedule.OutShift` -> `y >> (plan.Schedule.OutShift - 1)`
    //         (the result of a ladder that ends on the host doubles)
    // mutant: InverseSqrtLadderLauncher.cs:Run
    //         `top = ReadTopWords(workspace, targetOperand, rented, topNeeded);` -> `ReadTopWords(workspace,
    //         targetOperand, rented, topNeeded - 1)` (the words of the top lack the word of the deepest host level:
    //         refused)
    // input: h = 2 .. 5956 (SplitShapes), the all ones operand, the power of four and a seeded random operand; the
    // splits
    //        of SplitVariants and the default one
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(SplitShapes))]
    public void InverseSqrtLadder_EverySplit_GivesTheModelsResultAndTrace(int operandWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var marginWords = operandWords / 2;
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var traceWords = 2 + schedule.Levels.ToArray().Sum(level => level.P);
        var random = new Random(9101 + operandWords);
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        var splits = SplitVariants.Select(split => ((int?)split.HostMaxLength, (int?)split.SingleBlockLength))
            .Append((null, null)).ToArray();

        foreach (var (operandName, operand) in KernelOperands(operandWords, random, wide: operandWords > 40))
        {
            var seed = InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords);
            var model = InverseSqrtLadderReference.Run(operand, schedule, seed);
            foreach (var (hostMaxLength, singleBlockLength) in splits)
            {
                var where = $"h={operandWords} m={marginWords} {operandName} host length {hostMaxLength} "
                    + $"single-block length {singleBlockLength}";

                var (x, traceValue) = RunLadder(
                    workspace, operand, operandWords, marginWords, traceWords, hostMaxLength, singleBlockLength);

                Assert.True(x == model.X, $"{where}: x differs from the model");
                Assert.True(Words(traceValue, 0, 2) == seed, $"{where}: the seed echo");
                Assert.True(traceValue >> (32 * traceWords) == AllOnes(4), $"{where}: the trace overran");
                var offset = 2;
                for (var i = 0; i < schedule.LevelCount; i++)
                {
                    var p = schedule.Levels[i].P;
                    Assert.True(Words(traceValue, offset, p) == model.Levels[i].Y, $"{where}: Y of level {i} (p={p})");
                    offset += p;
                }

                AssertLaunchShapes(workspace, schedule,
                    hostMaxLength ?? InverseSqrtLadderLauncher.HostMaxLength,
                    singleBlockLength ?? InverseSqrtLadderLauncher.SingleBlockMaxLength, where);
            }
        }
    }

    // The default split on the sizes of the design: h = 5956 runs 9 levels on the host and the rest on the grid, with
    // no launch of one block; 3000 words put the level of exactly 512 points on the host; 128 words run on the host to
    // the end and launch nothing; 2 words are all on the host (two levels). The result is the model's. The shape of the
    // grid launch (48 blocks on the machine that measured it) is the one the clamped grid size gives.
    // mutant: InverseSqrtLadderLauncher.cs:CountLevelsUpTo
    //         `if (levels[i].Length > maxLength)` -> `if (levels[i].Length >= maxLength)` (the level of 512 points runs
    //         on the grid: the values are the same, the count of host levels shows it)
    // mutant: InverseSqrtLadderLauncher.cs:PlanLaunches
    //         `var firstFullLevel = FirstLevelAbove(schedule, singleBlockMaxLength, hostLevels);` with the single-block
    //         length 1024 instead of the default 512 (a level of 1024 points runs in one block)
    // input: h = 2, 128, 255, 3000 and 5956 under the default overrides
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(2, -1, false, false)]
    [InlineData(128, -1, false, false)]
    [InlineData(255, -1, false, false)]
    [InlineData(3000, 9, false, true)]
    [InlineData(5956, 9, false, true)]
    public void InverseSqrtLadder_DefaultSplit_PlacesTheLevelsOnTheHostAndTheGrid(int operandWords,
        int expectedHostLevels, bool launchesOneBlock, bool launchesGrid)
    {
        CudaCapability.EnsureGpuAvailable();
        var marginWords = operandWords / 2;
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var hostLevels = expectedHostLevels < 0 ? schedule.LevelCount : expectedHostLevels;
        var traceWords = 2 + schedule.Levels.ToArray().Sum(level => level.P);
        var random = new Random(9201 + operandWords);
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);

        foreach (var (operandName, operand) in KernelOperands(operandWords, random, wide: operandWords > 40))
        {
            var where = $"h={operandWords} {operandName}";
            var model = InverseSqrtLadderReference.Run(
                operand, schedule, InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords));
            var runsBefore = workspace.InverseSqrtLadderRuns;

            var (x, _) = RunLadder(workspace, operand, operandWords, marginWords, traceWords, null, null);

            Assert.True(x == model.X, $"{where}: x differs from the model");
            Assert.Equal(runsBefore + 1, workspace.InverseSqrtLadderRuns);
            var shapes = workspace.LastInverseSqrtLadderLaunchShapes;
            Assert.True(shapes.HostLevels == hostLevels, $"{where}: {shapes.HostLevels} host levels, not {hostLevels}");
            Assert.True((shapes.SingleBlock is not null) == launchesOneBlock, $"{where}: launch of one block");
            Assert.True((shapes.Full is not null) == launchesGrid, $"{where}: launch of the grid");
            AssertLaunchShapes(workspace, schedule,
                InverseSqrtLadderLauncher.HostMaxLength,
                InverseSqrtLadderLauncher.SingleBlockMaxLength, where);
            if (launchesGrid)
            {
                Assert.True(schedule.Levels[hostLevels].Length > 512 && schedule.Levels[hostLevels - 1].Length <= 512,
                    $"{where}: the host's levels end at {schedule.Levels[hostLevels - 1].Length} points");
            }
        }
    }

    // A ladder that runs on the host to its end gives the result of the model in a result buffer that is a piece of a
    // larger one, and writes no word above the piece: the words of the result are exactly n + m and the next four are
    // still all ones. The result is within the contract 0 <= floor(2^B / sqrt(X)) - x <= 1, and nothing was launched.
    // mutant: InverseSqrtLadderLauncher.cs:RunOnHost
    //         `resultBuffer.DevicePointer, y >> plan.Schedule.OutShift, resultBuffer.NumWords)` ->
    //         `resultBuffer.NumWords + 1` (a word above the result is written)
    // mutant: InverseSqrtLadderLauncher.cs:RunOnHost
    //         `y >> plan.Schedule.OutShift` -> `y >> (plan.Schedule.OutShift + 1)`
    //         (the result halves)
    // input: h = 2, 3, 4, 32, 200 and 255 with the margin h / 2 and 0, the all ones operand, the power of four, a
    //        seeded random operand
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(32)]
    [InlineData(200)]
    [InlineData(255)]
    public void InverseSqrtLadder_AllLevelsOnTheHost_WritesTheResultAndNothingAbove(int operandWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(9301 + operandWords);
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);

        foreach (var marginWords in new[] { operandWords / 2, 0 }.Distinct())
        {
            var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
            Assert.Equal(schedule.LevelCount, InverseSqrtLadderLauncher.HostLevelCount(schedule));
            var resultWords = operandWords + marginWords;
            foreach (var (operandName, operand) in KernelOperands(operandWords, random, wide: operandWords > 40))
            {
                var where = $"h={operandWords} m={marginWords} {operandName}";
                var model = InverseSqrtLadderReference.Run(
                    operand, schedule, InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords));
                using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
                using var storage = GpuBigUInt.FromBigInteger(workspace, AllOnes(resultWords + 4), resultWords + 4);
                var result = new GpuBigUInt(workspace, storage.Handle.Slice(0, resultWords));

                using (new LadderOverrides(minWords: 2, check: true))
                {
                    GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, result, marginWords);
                }

                var value = storage.ToBigInteger();
                var x = value & AllOnes(resultWords);
                Assert.True(value >> (32 * resultWords) == AllOnes(4), $"{where}: a word above the result was written");
                Assert.True(x == model.X, $"{where}: x differs from the model");
                var error = InverseSqrtLadderReference.FloorScaledInverseSqrt(operand, 32 * resultWords) - x;
                Assert.True(error >= 0 && error <= 1, $"{where}: floor(2^B / sqrt(X)) - x = {error}");
                var shapes = workspace.LastInverseSqrtLadderLaunchShapes;
                Assert.True(shapes.SingleBlock is null && shapes.Full is null, $"{where}: a kernel was launched");
                Assert.Equal(schedule.LevelCount, shapes.HostLevels);
            }
        }
    }

    // The edge cases of the normalization: the lowest normalized operand (top word 2^30) takes the ladder, the one
    // below it (top word 2^30 - 1, bit length 32n - 2) goes to the Newton-Raphson kernel, and each result is the
    // model's or the Newton kernel's.
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryApproximateInverseSqrtLadder
    //         `operand.Handle.Slice(n - topCount, topCount).DevicePointer` -> `operand.Handle.Slice(n - topCount - 1,
    //         topCount).DevicePointer` (the words one below the top: the seed and the A_k come from another place)
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryLeadingBitsOfNormalized
    //         `if (highest < 1u << 30)` -> `if (highest <= 1u << 30)` (the lowest normalized operand does not take the
    //         ladder)
    // input: n = 2, 3, 8, 33, 300; the operands of NormalizationEdgeOperands
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(33)]
    [InlineData(300)]
    public void InverseSqrtLadder_NormalizationEdge_DecidesWhichKernelRuns(int operandWords)
    {
        CudaCapability.EnsureGpuAvailable();
        const int MarginWords = 3;
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, MarginWords);
        var low = BigInteger.One << (32 * operandWords - 2);

        foreach (var (name, operand) in NormalizationEdgeOperands(operandWords))
        {
            var where = $"n={operandWords} {name}";
            var normalized = operand >= low;
            using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
            using var result = new GpuBigUInt(workspace, operandWords + MarginWords);
            using var newton = new GpuBigUInt(workspace, operandWords + MarginWords);
            var runsBefore = workspace.InverseSqrtLadderRuns;

            using (new LadderOverrides(minWords: 2))
            {
                GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, result, MarginWords);
            }

            using (new LadderOverrides(minWords: int.MaxValue))
            {
                GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, newton, MarginWords);
            }

            var x = result.ToBigInteger();
            Assert.Equal(runsBefore + (normalized ? 1 : 0), workspace.InverseSqrtLadderRuns);
            var expected = normalized
                ? InverseSqrtLadderReference.Run(
                    operand, schedule, InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords)).X
                : newton.ToBigInteger();
            Assert.True(x == expected, $"{where}: x is not the {(normalized ? "model's" : "Newton-Raphson kernel's")}");
        }
    }

    // The leading bits from the top words that the ladder reads from the device are what ReadLeadingBits gives on the
    // device for the normalized operands, at the edges of the normalization.
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryLeadingBitsOfNormalized
    //         `if (highest < 1u << 30)` -> `if (highest <= 1u << 30)` (the lowest normalized operand is refused)
    // input: n = 2, 3, 8, 33, 300; the normalized operands of NormalizationEdgeOperands
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(33)]
    [InlineData(300)]
    public void TryLeadingBitsOfNormalized_NormalizationEdge_MatchesTheDeviceRead(int operandWords)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        var low = BigInteger.One << (32 * operandWords - 2);

        foreach (var (name, operand) in NormalizationEdgeOperands(operandWords).Where(o => o.Value >= low))
        {
            using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
            workspace.Provider.ReadLeadingBits(workspace, operandBuffer, out var bitLength, out var leadingBits);
            var topCount = Math.Min(operandWords, 3);
            var topWords = new uint[topCount];
            Words(operand >> (32 * (operandWords - topCount)), 0, topCount).WriteLimbs(topWords);

            var found = GpuBigIntDivRem.TryLeadingBitsOfNormalized(
                topWords, operandWords, out var topBitLength, out var topLeading);

            Assert.True(
                found && topBitLength == bitLength && topLeading == leadingBits,
                $"n={operandWords} {name}: the top words give ({topBitLength}, {topLeading:X}), "
                + $"the device ({bitLength}, {leadingBits:X})");
        }
    }

    // The operands at the edge of the normalization (bit length 32n or 32n - 1) and below it
    private static List<(string Name, BigInteger Value)> NormalizationEdgeOperands(int operandWords)
    {
        var random = new Random(9401 + operandWords);
        var low = BigInteger.One << (32 * operandWords - 2);
        var lowWords = 32 * (operandWords - 1);
        return
        [
            ("lowest normalized", low),
            ("lowest normalized + 1", low + 1),
            ("top word 0x40000000, ones below",
                ((BigInteger)0x40000000 << lowWords) | ((BigInteger.One << lowWords) - 1)),
            ("one below the lowest", low - 1),
            ("top word 0x3FFFFFFF, ones below",
                ((BigInteger)0x3FFFFFFF << lowWords) | ((BigInteger.One << lowWords) - 1)),
            ("all ones", (BigInteger.One << (32 * operandWords)) - 1),
            ("2^(32n-1)", BigInteger.One << (32 * operandWords - 1)),
            ("2^(32n-1) - 1", (BigInteger.One << (32 * operandWords - 1)) - 1),
            ("random normalized", InverseSqrtLadderReference.RandomBelow(
                random, low, BigInteger.One << (32 * operandWords))),
        ];
    }

    // The final result of the public Sqrt with the ladder switched on: the exact floor of the square root of operands
    // that are normalized after the shift and operands that are not, at the root sizes where the split of the levels
    // changes (a ladder of 255 words is the last that has no level above 512 points) and around them.
    // mutant: InverseSqrtLadderLauncher.cs:UploadFirstY
    //         `var yBuffer = (plan.HostLevels & 1) == 0 ? scratch.YEven : scratch.YOdd;` -> `? scratch.YOdd :
    //         scratch.YEven` (the sizes with a host's level before a device's one)
    // input: roots of 1 .. 12, 127, 128, 129 and 245 .. 262 words; the all ones operand, powers of two, 2^k - 1,
    //        2^k + 1, an operand with the top word 1, an exact square and its neighbours, seeded random operands
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(SqrtSizes))]
    public void Sqrt_LadderOn_IsTheExactFloorAroundTheSplit(int rootWords)
    {
        AssertSqrtFloorsMatch(rootWords);
    }

    /// <summary>The root words of the fast sqrt check.</summary>
    public static TheoryData<int> SqrtSizes()
    {
        var data = new TheoryData<int>();
        foreach (var words in Enumerable.Range(1, 12).Concat([127, 128, 129]).Concat(Enumerable.Range(245, 18)))
        {
            data.Add(words);
        }

        return data;
    }

    // The operands of a root of rootWords words: every value has up to 2 * rootWords words
    private static List<(string Name, BigInteger Value)> SqrtOperands(int rootWords, Random random)
    {
        var bits = 64 * rootWords;
        var operands = new List<(string, BigInteger)>
        {
            ("all ones", (BigInteger.One << bits) - 1),
            ("2^(bits-1)", BigInteger.One << (bits - 1)),
            ("2^(bits-2)", BigInteger.One << (bits - 2)),
            ("2^(bits-1) - 1", (BigInteger.One << (bits - 1)) - 1),
            ("2^(bits-1) + 1", (BigInteger.One << (bits - 1)) + 1),
            ("top word 1", BigInteger.One << (bits - 32)),
            ("top word 1, ones below", (BigInteger.One << (bits - 32)) | ((BigInteger.One << (bits - 32)) - 1)),
            ("2^(bits/2)", BigInteger.One << (bits / 2)),
            ("2^32 + 1", (BigInteger.One << 32) + 1),
            ("random",
                InverseSqrtLadderReference.RandomBelow(random, BigInteger.One << (bits - 2), BigInteger.One << bits)),
            ("random short", InverseSqrtLadderReference.RandomBelow(random, 1, BigInteger.One << (bits / 2 + 1))),
        };
        var root = InverseSqrtLadderReference.RandomBelow(
            random, BigInteger.One << (bits / 2 - 1), BigInteger.One << (bits / 2));
        foreach (var delta in new[] { -1, 0, 1 })
        {
            operands.Add(($"square {delta:+0;-0;+0}", root * root + delta));
        }

        return operands.Where(o => o.Item2.Sign > 0).ToList();
    }

    private static void AssertSqrtFloorsMatch(int rootWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(9501 + rootWords);
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        if (rootWords > workspace.SqrtPrecisionDoublingThresholdWords)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rootWords), "the precision doubling of the host takes this root");
        }

        foreach (var (name, operand) in SqrtOperands(rootWords, random))
        {
            using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, 2 * rootWords);
            using var root = new GpuBigUInt(workspace, rootWords);
            var laddersBefore = workspace.InverseSqrtLadderRuns;

            using (new LadderOverrides(minWords: 1))
            {
                GpuBigIntDivRem.Sqrt(operandBuffer, root);
            }

            GpuBigIntSqrtTests.AssertIsFloorSquareRootByDefinition(
                operand, root.ToBigInteger(), $"root words {rootWords} {name}");
            Assert.True(
                workspace.InverseSqrtLadderRuns - laddersBefore == 1, $"root words {rootWords} {name}: ladders");
        }
    }

    // The sweep: the public Sqrt is the exact floor at every root size of 1 .. 640 words, and at every 97th size above
    // them up to 11914 words, and at the threshold of the ladder, for the boundary and seeded random operands (a sweep
    // of every size takes too long). The sizes where the split of
    // the levels changes are checked one by one in Sqrt_LadderOn_SwitchPointRoots_IsTheExactFloor.
    // input: every root of 1 .. 640 words; the roots 641 + 97k up to 11914 words, 11914 words, and the threshold
    [SkippableFact]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void Sqrt_LadderOn_EveryRootSize_IsTheExactFloor()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        const int LargestSwept = 11914;
        var sizes = Enumerable.Range(1, 640)
            .Concat(Enumerable.Range(0, LargestSwept / 97 + 1).Select(k => 641 + 97 * k)
                .Where(size => size < LargestSwept))
            .Append(LargestSwept)
            .Append(workspace.SqrtPrecisionDoublingThresholdWords);
        foreach (var rootWords in sizes)
        {
            AssertSqrtFloorsMatch(rootWords);
        }
    }

    /// <summary>
    /// The root sizes above the 640 of the sweep at which the split of the levels changes, each with the size on either
    /// side: the ladder of a root of <c>r</c> words has <c>h = r + 1</c> operand words and the margin <c>h / 2</c>.
    /// </summary>
    public static TheoryData<int> SwitchPointRoots()
    {
        var data = new TheoryData<int>();
        foreach (var root in SwitchPointRootList())
        {
            data.Add(root);
        }

        return data;
    }

    // The default of GpuWorkspace.SqrtPrecisionDoublingThresholdWords, the largest root of the ladder; the theory data
    // is built without a workspace, and the check of the sizes throws when a root is above the workspace's threshold
    private const int DefaultThresholdWords = 262142;

    private static SortedSet<int> SwitchPointRootList()
    {
        var roots = new SortedSet<int>();
        // A root of r words has r + 1 operand words; one more shows a change just above the threshold
        foreach (var operandWords in InverseSqrtLadderHostLevelsTests.SplitChangeSizes(DefaultThresholdWords + 2))
        {
            for (var root = operandWords - 2; root <= operandWords; root++)
            {
                if (root is > 640 and <= DefaultThresholdWords)
                {
                    roots.Add(root);
                }
            }
        }

        return roots;
    }

    // The public Sqrt is the exact floor at the root sizes where the split of the levels between the host and the grid,
    // or the grid's transform, changes above the 640 words of the sweep (1017, 1025, 2033, 2049, 4065, 4097, 8129 and
    // 8193 among them) and on both sides of each. They are computed from the schedule, not listed.
    // input: the roots of SwitchPointRoots, the boundary and seeded random operands of the sweep
    [SkippableTheory]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(SwitchPointRoots))]
    public void Sqrt_LadderOn_SwitchPointRoots_IsTheExactFloor(int rootWords)
    {
        AssertSqrtFloorsMatch(rootWords);
    }

    // The switch points that the test above covers include the ones the review named: a computed list that lost them
    // would check nothing at the sizes above 640 words.
    [Fact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void SwitchPointRoots_DefaultThreshold_ContainTheSplitChangesAbove640()
    {
        var roots = SwitchPointRootList();

        foreach (var root in new[] { 1016, 1017, 1018, 1024, 1025, 1026, 2032, 2033, 2034, 2048, 2049, 2050, 4064, 4065,
                     4066, 4096, 4097, 4098, 8128, 8129, 8130, 8192, 8193, 8194, 16382, 16383, 131070, 131071, 262142 })
        {
            Assert.Contains(root, roots);
        }
    }

    // The default split against the device alone at the sizes where the split changes: the same x and the same Y of
    // every level, the operands the boundary ones and seeded random values.
    // input: the split-change sizes up to 6000 words, with the margin h / 2
    [SkippableFact]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void InverseSqrtLadder_SplitChangeSizes_DefaultSplitEqualsTheDeviceAlone()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        foreach (var operandWords in InverseSqrtLadderHostLevelsTests.SplitChangeSizes(6000))
        {
            var marginWords = operandWords / 2;
            var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
            var traceWords = 2 + schedule.Levels.ToArray().Sum(level => level.P);
            var random = new Random(9601 + operandWords);
            var low = BigInteger.One << (32 * operandWords - 2);
            var high = BigInteger.One << (32 * operandWords);
            var operands = new List<(string Name, BigInteger Value)>(
                InverseSqrtLadderReference.Operands(operandWords, random))
            {
                ("2^(32h-2) + 2^(16h)", low + (BigInteger.One << (16 * operandWords))),
                ("2^(32h) - 2^(16h)", high - (BigInteger.One << (16 * operandWords))),
                ("top word 0x40000000", (BigInteger)0x40000000 << (32 * (operandWords - 1))),
            };

            foreach (var (name, operand) in operands)
            {
                var where = $"h={operandWords} {name}";
                var model = InverseSqrtLadderReference.Run(
                    operand, schedule, InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords));
                var device = RunLadder(workspace, operand, operandWords, marginWords, traceWords, 0, 1024);
                var split = RunLadder(workspace, operand, operandWords, marginWords, traceWords, null, null);

                Assert.True(device.X == model.X, $"{where}: the device alone differs from the model");
                Assert.True(split.X == device.X, $"{where}: the default split differs from the device alone");
                Assert.True(split.Trace == device.Trace, $"{where}: the trace of the default split differs");
            }
        }
    }
}
