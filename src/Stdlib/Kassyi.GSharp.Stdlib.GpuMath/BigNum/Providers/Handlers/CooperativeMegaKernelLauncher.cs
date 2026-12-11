using System.Collections.Concurrent;
using OverrideCacheKey =
    (System.IntPtr Function, long ContextId, int Device, uint DynamicSharedMemBytes, long Generation);

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Resolves cooperative launch block sizes via <see cref="CooperativeLaunchOccupancy"/> and orchestrates the
/// NTT cooperative mega-kernel launches for <see cref="KernelAdvancedMathHandler"/>: three primes of 32-bit digits for
/// the inverse square root and the reciprocal, two primes of 16-bit digits for the modular exponentiation.
/// </summary>
internal static class CooperativeMegaKernelLauncher
{
    private const string InverseSqrtKernelName = "GpuBigIntSqrtKernels.InverseSqrtNewtonRaphsonMegaKernel";
    private const string InverseSqrtLadderKernelName = "GpuBigIntSqrtKernels.InverseSqrtLadderMegaKernel";
    private const string ReciprocalKernelName = "GpuBigIntDivRemKernels.ReciprocalNewtonRaphsonMegaKernel";
    internal const string ModPowKernelName = "GpuBigIntDivRemKernels.ModPowNttMegaKernel";

    private static readonly AsyncLocal<OverrideState?> s_candidateBlockSizesOverride = new();

    /// <summary>
    /// Gets or sets an optional candidate block size list used by tests and benchmarks to force or compare specific
    /// cooperative block sizes without touching the default occupancy cache.
    /// </summary>
    internal static int[]? CandidateBlockSizesOverride
    {
        get => s_candidateBlockSizesOverride.Value?.Candidates;
        set => s_candidateBlockSizesOverride.Value = value is null ? null : new OverrideState(value);
    }

    /// <summary>
    /// The longest transform, in points, of a level of the inverse square root ladder that runs on the host: the
    /// levels of at most 255 words take less time in <see cref="BigInteger"/> than in a launch of the kernel. The
    /// longer levels run on the grid of the widest level.
    /// </summary>
    internal const int InverseSqrtLadderHostMaxLength = 512;

    /// <summary>
    /// The longest transform, in points, of a level of the inverse square root ladder that the launch of one block runs
    /// after the levels of the host; the levels above it run on the grid of the widest level. It is the host's longest
    /// transform, so that no level runs in one block by default.
    /// </summary>
    internal const int InverseSqrtLadderSingleBlockMaxLength = InverseSqrtLadderHostMaxLength;

    private static readonly AsyncLocal<int?> s_inverseSqrtLadderMinWordsOverride = new();
    private static readonly AsyncLocal<int?> s_inverseSqrtLadderHostMaxLengthOverride = new();
    private static readonly AsyncLocal<int?> s_inverseSqrtLadderSingleBlockMaxLengthOverride = new();
    private static readonly AsyncLocal<bool?> s_inverseSqrtLadderCheckOverride = new();
    private static readonly AsyncLocal<GpuBigUInt?> s_inverseSqrtLadderTraceOverride = new();

    /// <summary>
    /// The fewest operand words at which the approximate inverse square root runs the precision-doubling ladder
    /// instead of the Newton-Raphson iterations. An operand of one word never runs it.
    /// </summary>
    internal const int InverseSqrtLadderMinWords = 2;

    /// <summary>
    /// Gets or sets the fewest operand words at which the approximate inverse square root runs the precision-doubling
    /// ladder instead of the Newton-Raphson iterations, for tests and measurements; null (the default) is
    /// <see cref="InverseSqrtLadderMinWords"/>, <see cref="int.MaxValue"/> never runs the ladder.
    /// </summary>
    internal static int? InverseSqrtLadderMinWordsOverride
    {
        get => s_inverseSqrtLadderMinWordsOverride.Value;
        set => s_inverseSqrtLadderMinWordsOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets the longest transform, in points, of a level that the ladder runs on the host, for tests and
    /// measurements; 0 runs every level on the device, null (the default) is
    /// <see cref="InverseSqrtLadderHostMaxLength"/>.
    /// </summary>
    internal static int? InverseSqrtLadderHostMaxLengthOverride
    {
        get => s_inverseSqrtLadderHostMaxLengthOverride.Value;
        set => s_inverseSqrtLadderHostMaxLengthOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets the longest transform, in points, that the launch of one block of the ladder runs, for tests and
    /// measurements; null (the default) is <see cref="InverseSqrtLadderSingleBlockMaxLength"/>.
    /// </summary>
    internal static int? InverseSqrtLadderSingleBlockMaxLengthOverride
    {
        get => s_inverseSqrtLadderSingleBlockMaxLengthOverride.Value;
        set => s_inverseSqrtLadderSingleBlockMaxLengthOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets whether the ladder checks the residual of every level on the device; null (the default) checks in
    /// a Debug build only.
    /// </summary>
    internal static bool? InverseSqrtLadderCheckOverride
    {
        get => s_inverseSqrtLadderCheckOverride.Value;
        set => s_inverseSqrtLadderCheckOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets the buffer that receives the seed (words 0 and 1) and then the <c>Y</c> of every level of the
    /// ladder, for tests; it needs <c>2 + sum of the level words</c> words. Null (the default) records nothing.
    /// </summary>
    internal static GpuBigUInt? InverseSqrtLadderTraceOverride
    {
        get => s_inverseSqrtLadderTraceOverride.Value;
        set => s_inverseSqrtLadderTraceOverride.Value = value;
    }

    /// <summary>
    /// The inverse square root of <paramref name="targetOperand"/> by the precision-doubling ladder: the result of
    /// the approximate Newton-Raphson kernel (never above <c>floor(2^B / sqrt(a))</c>, within
    /// <see cref="GpuBigIntDivRem.ApproximateInverseSqrtMaxError"/> below it), from the two-word
    /// <paramref name="seed"/>. The levels whose transforms fit <see cref="InverseSqrtLadderHostMaxLength"/> points
    /// run on the host, the levels up to <see cref="InverseSqrtLadderSingleBlockMaxLength"/> points after them in one
    /// launch of one block, and the others in a launch of the widest level's shape, on the same stream with no wait
    /// between the launches. A ladder whose levels all run on the host launches nothing.
    /// </summary>
    /// <param name="handler">The provider handler that owns the transform tables.</param>
    /// <param name="workspace">The GPU workspace.</param>
    /// <param name="targetOperand">The operand <c>a</c> of <c>h</c> words.</param>
    /// <param name="resultBuffer">Receives the result.</param>
    /// <param name="marginWords">The extra words of precision above the operand size.</param>
    /// <param name="seed">The first <c>Y</c> of two words.</param>
    /// <param name="topWords">The top words of the operand, lowest word first, when the caller has read them already;
    /// the launcher reads the words that the host levels need from the device when they are fewer.</param>
    internal static void InverseSqrtLadderMega(
        KernelAdvancedMathHandler handler,
        GpuWorkspace workspace,
        GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer,
        int marginWords,
        BigInteger seed,
        ReadOnlySpan<uint> topWords = default)
    {
        var h = targetOperand.NumWords;
        var schedule = InverseSqrtLadderSchedule.Build(h, marginWords);
        var hostLevels = InverseSqrtLadderHostLevelCount(schedule);
        var plan = PlanLadderLaunches(workspace, schedule, hostLevels);
        var trace = InverseSqrtLadderTraceOverride;
        if (trace is { } traceBuffer && traceBuffer.NumWords < plan.TraceWords)
        {
            throw new ArgumentException(
                $"The ladder trace needs {plan.TraceWords} words for {plan.Schedule.LevelCount} levels, but the "
                + $"buffer has {traceBuffer.NumWords}.");
        }

        var checksResidual = InverseSqrtLadderCheckOverride ?? IsDebugBuild;
        var top = topWords;
        var topNeeded = InverseSqrtLadderHostLevels.TopWordCount(schedule, hostLevels);
        if (top.Length < topNeeded)
        {
            top = ReadTopWords(workspace, targetOperand, topNeeded);
        }

        if (hostLevels == schedule.LevelCount)
        {
            RunInverseSqrtLadderOnHost(workspace, resultBuffer, plan, seed, top, checksResidual, trace);
            return;
        }

        using var buffers = new NttWorkspaceBuffers(
            workspace, NttWorkspaceBuffers.MegaKernelResidueCount32, plan.MaxProductWords, plan.MaxProductWords,
            plan.CarryChunkSize, handler);
        plan.ThrowIfBlockCarriesTooSmall(buffers.BlockCarries.NumWords);

        using var levelTable = CreateDeviceWords(
            workspace, InverseSqrtLadderTable.Create(plan.Schedule, buffers.TransformLength, checksResidual));
        using var scratch = InverseSqrtLadderScratch.Create(
            workspace, plan.MaxProductWords, plan.MaxDw, plan.Schedule.Levels[^1].P);
        if (hostLevels == 0)
        {
            WriteSeed(workspace, scratch.YEven, seed);
        }
        else
        {
            // The first level of the device reads the Y of the last host level where the parity of its index says
            var y = RunHostLevels(workspace, plan, seed, top, checksResidual, trace);
            var words = new uint[schedule.Levels[hostLevels - 1].P];
            y.WriteLimbs(words);
            var yBuffer = (hostLevels & 1) == 0 ? scratch.YEven : scratch.YOdd;
            workspace.Provider.CopyHostToDevice(yBuffer.DevicePointer, words, words.Length, workspace.Stream);
        }

        var ctx = BuildSqrtContext(targetOperand, resultBuffer, null, h, marginWords, 32 * h, 0, buffers,
            scratch.ToSqrtScratch());
        ctx.CorrectionStatus = workspace.CorrectionStatusProxy;
        ctx.LadderLevels = levelTable.ToProxy();
        if (trace is { } tracePointer)
        {
            ctx.LadderTrace = tracePointer.ToProxy();
        }

        // The seed is words 0 and 1 of the trace, then the levels one after the other
        if (plan.SingleBlockShape is { } singleBlock)
        {
            ctx.Dimensions.LadderFirstLevel = plan.HostLevels;
            ctx.Dimensions.LadderLevelEnd = plan.FirstFullLevel;
            ctx.Dimensions.LadderTraceOffset = plan.SingleBlockTraceOffset;
            LaunchInverseSqrtLadderMegaKernel(workspace, in ctx, singleBlock);

            // The first launch may have reported a residual out of range: the next read must check the status even when
            // the second launch's submission throws.
            workspace.CorrectionStatus?.MarkPending();
        }

        if (plan.FullShape is { } fullLaunch)
        {
            ctx.Dimensions.LadderFirstLevel = plan.FirstFullLevel;
            ctx.Dimensions.LadderLevelEnd = plan.Schedule.LevelCount;
            ctx.Dimensions.LadderTraceOffset = plan.FullTraceOffset;
            LaunchInverseSqrtLadderMegaKernel(workspace, in ctx, fullLaunch);
            workspace.CorrectionStatus?.MarkPending();
        }

        workspace.RecordInverseSqrtLadderLaunchShapes(plan.SingleBlockShape, plan.FullShape, plan.HostLevels);
        workspace.CountInverseSqrtLadder();
    }

    /// <summary>
    /// The levels of <paramref name="schedule"/> that run on the host: those at the start of the ladder whose transform
    /// has at most <see cref="InverseSqrtLadderHostMaxLength"/> points (the lengths never decrease, so they are one run
    /// from the first level).
    /// </summary>
    /// <param name="schedule">The levels.</param>
    /// <returns>The number of host levels, from 0 to the level count.</returns>
    internal static int InverseSqrtLadderHostLevelCount(InverseSqrtLadderSchedule schedule)
    {
        var maxLength = InverseSqrtLadderHostMaxLengthOverride ?? InverseSqrtLadderHostMaxLength;
        return CountLevelsUpTo(schedule, maxLength);
    }

    /// <summary>
    /// The top words of an operand of <paramref name="operandWords"/> words that the ladder reads on the host: the
    /// words of the deepest host level's <c>A_k</c>, and at least the three that the seed takes its leading 64 bits
    /// from (the two of a two-word operand).
    /// </summary>
    /// <param name="operandWords">The words <c>h</c> of the operand.</param>
    /// <param name="marginWords">The margin words.</param>
    /// <returns>The words to read.</returns>
    internal static int InverseSqrtLadderTopWordCount(int operandWords, int marginWords)
    {
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var hostWords = InverseSqrtLadderHostLevels.TopWordCount(schedule, InverseSqrtLadderHostLevelCount(schedule));
        return Math.Max(Math.Min(operandWords, 3), hostWords);
    }

    // Reads the top words of the operand: one copy and the wait of the stream
    private static uint[] ReadTopWords(GpuWorkspace workspace, GpuBigUInt operand, int count)
    {
        var words = new uint[count];
        var firstWord = operand.NumWords - count;
        workspace.Provider.CopyDeviceToHost(
            words, operand.Handle.Slice(firstWord, count).DevicePointer, count, workspace.Stream);
        return words;
    }

    // The levels on the host, with the host's trace copied to the device trace
    private static BigInteger RunHostLevels(GpuWorkspace workspace, LadderLaunchPlan plan, BigInteger seed,
        ReadOnlySpan<uint> top, bool checksResidual, GpuBigUInt? trace)
    {
        // The seed and the host levels' words of the trace, which the kernel does not write for these levels
        var hostTrace = trace is null ? null : new uint[plan.SingleBlockTraceOffset];
        var outcome = InverseSqrtLadderHostLevels.Run(
            plan.Schedule, seed, top, plan.HostLevels, checksResidual, hostTrace);
        if (trace is { } traceBuffer && hostTrace is not null)
        {
            workspace.Provider.CopyHostToDevice(
                traceBuffer.DevicePointer, hostTrace, hostTrace.Length, workspace.Stream);
        }

        if (outcome.ResidualOutOfRange)
        {
            // The same failure as the check of the kernel, reported at the next read of the stream
            workspace.CorrectionStatus?.ReportHostFailure(GpuBigIntDivRemKernels.InverseSqrtLadderResidualOutOfRange);
        }

        return outcome.Y;
    }

    // Every level on the host: the result is the last level's Y shifted, written in one copy; nothing is launched
    private static void RunInverseSqrtLadderOnHost(GpuWorkspace workspace, GpuBigUInt resultBuffer,
        LadderLaunchPlan plan, BigInteger seed, ReadOnlySpan<uint> top, bool checksResidual, GpuBigUInt? trace)
    {
        var y = RunHostLevels(workspace, plan, seed, top, checksResidual, trace);
        var words = new uint[resultBuffer.NumWords];
        (y >> plan.Schedule.OutShift).WriteLimbs(words);
        workspace.Provider.CopyHostToDevice(resultBuffer.DevicePointer, words, words.Length, workspace.Stream);
        workspace.RecordInverseSqrtLadderLaunchShapes(null, null, plan.HostLevels);
        workspace.CountInverseSqrtLadder();
    }

    /// <summary>
    /// The launches of one ladder: the levels below <see cref="HostLevels"/> run on the host, those from there to the
    /// break in one block, the others, if any, in the widest level's shape, with the sizes that the scratch of the
    /// launches needs.
    /// </summary>
    /// <param name="Schedule">The levels.</param>
    /// <param name="HostLevels">The number of levels that run on the host.</param>
    /// <param name="FirstFullLevel">The index of the first level of the second launch, or the level count when there
    /// is none.</param>
    /// <param name="SingleBlockShape">The shape of the launch of one block, or null when no level is left between the
    /// host's and the grid's.</param>
    /// <param name="FullShape">The shape of the launch of the widest level's shape, or null when the ladder ends below
    /// the break.</param>
    /// <param name="TraceWords">The words of a trace that holds the seed and every level.</param>
    /// <param name="SingleBlockTraceOffset">The trace word where the launch of one block writes its first level; the
    /// words before it are the host's.</param>
    /// <param name="FullTraceOffset">The trace word where the launch of the grid writes its first level.</param>
    /// <param name="MaxProductWords">The words of the widest product.</param>
    /// <param name="MaxDw">The words of the widest correction.</param>
    internal sealed record LadderLaunchPlan(
        InverseSqrtLadderSchedule Schedule,
        int HostLevels,
        int FirstFullLevel,
        LaunchShape? SingleBlockShape,
        LaunchShape? FullShape,
        int TraceWords,
        int SingleBlockTraceOffset,
        int FullTraceOffset,
        int MaxProductWords,
        int MaxDw)
    {
        /// <summary>
        /// The kernel resolves carries in chunks of one launch block, so the smaller block size of the launches sizes
        /// the block carries.
        /// </summary>
        public int CarryChunkSize => (int)((SingleBlockShape, FullShape) switch
        {
            ({ } single, { } full) => Math.Min(single.BlockDim, full.BlockDim),
            ({ } single, null) => single.BlockDim,
            (null, { } full) => full.BlockDim,
            _ => 0u
        });

        /// <summary>
        /// Throws when the block carries of <paramref name="blockCarryWords"/> words are too small for the last
        /// product of either launch.
        /// </summary>
        public void ThrowIfBlockCarriesTooSmall(int blockCarryWords)
        {
            if (SingleBlockShape is { } single)
            {
                KernelAdvancedMathHandler.ThrowIfBlockCarriesTooSmall(
                    blockCarryWords, ProductWords(Schedule.Levels[FirstFullLevel - 1]), (int)single.BlockDim);
            }

            if (FullShape is { } full)
            {
                KernelAdvancedMathHandler.ThrowIfBlockCarriesTooSmall(
                    blockCarryWords, MaxProductWords, (int)full.BlockDim);
            }
        }
    }

    // Splits the levels into the host's, the launch of one block and the launch of the widest shape, and sizes what the
    // launches need; a ladder with no level left for a launch gets no shape for it
    internal static LadderLaunchPlan PlanLadderLaunches(
        GpuWorkspace workspace, InverseSqrtLadderSchedule schedule, int hostLevels)
    {
        var levelCount = schedule.LevelCount;
        var singleBlockMaxLength = InverseSqrtLadderSingleBlockMaxLengthOverride
            ?? InverseSqrtLadderSingleBlockMaxLength;
        var firstFullLevel = FirstLevelAbove(schedule, singleBlockMaxLength, hostLevels);
        var maxProductWords = ProductWords(schedule.Levels[levelCount - 1]);

        // The seed is words 0 and 1 of the trace; each launch starts after the levels before it
        var maxDw = 0;
        var traceWords = 2;
        var singleBlockTraceOffset = 2;
        var fullTraceOffset = 2;
        for (var i = 0; i < levelCount; i++)
        {
            if (i == hostLevels)
            {
                singleBlockTraceOffset = traceWords;
            }

            if (i == firstFullLevel)
            {
                fullTraceOffset = traceWords;
            }

            maxDw = Math.Max(maxDw, schedule.Levels[i].Dw);
            traceWords += schedule.Levels[i].P;
        }

        // A ladder that runs on the host to its end has no launch to start at the end of the host's words
        if (hostLevels == levelCount)
        {
            singleBlockTraceOffset = traceWords;
        }

        // The levels from the host's to the break take one block
        var singleBlockShape = firstFullLevel > hostLevels
            ? PrepareLaunchShape(
                workspace,
                NttWorkspaceBuffers.MegaKernelResidueCount32,
                ProductWords(schedule.Levels[firstFullLevel - 1]),
                static () => GpuBigIntSqrtKernels.ResolveInverseSqrtLadderMegaKernel(),
                InverseSqrtLadderKernelName,
                smCount: 1)
            : (LaunchShape?)null;
        var fullShape = firstFullLevel < levelCount
            ? PrepareLaunchShape(
                workspace,
                NttWorkspaceBuffers.MegaKernelResidueCount32,
                maxProductWords,
                static () => GpuBigIntSqrtKernels.ResolveInverseSqrtLadderMegaKernel(),
                InverseSqrtLadderKernelName)
            : (LaunchShape?)null;
        return new LadderLaunchPlan(
            schedule, hostLevels, firstFullLevel, singleBlockShape, fullShape, traceWords, singleBlockTraceOffset,
            fullTraceOffset, maxProductWords, maxDw);
    }

    private static bool IsDebugBuild =>
#if DEBUG
        true;
#else
        false;
#endif

    // The words of the product A_k * S of a level, the widest product of the level
    private static int ProductWords(in InverseSqrtLadderLevel level) => level.P + 1 + level.AWords;

    // The number of levels from the first whose transform has at most maxLength points; the schedule keeps the lengths
    // from decreasing, so they are the levels before the first longer one
    private static int CountLevelsUpTo(InverseSqrtLadderSchedule schedule, int maxLength)
    {
        var levels = schedule.Levels;
        for (var i = 0; i < levels.Length; i++)
        {
            if (levels[i].Length > maxLength)
            {
                return i;
            }
        }

        return levels.Length;
    }

    // The index of the first level that the launch of the grid runs: the first whose transform is longer than maxLength
    // or the level count when none is, but never before the host's levels. The first level must fit one block or run
    // on the host.
    private static int FirstLevelAbove(InverseSqrtLadderSchedule schedule, int maxLength, int hostLevels)
    {
        var first = CountLevelsUpTo(schedule, maxLength);
        if (first == 0 && hostLevels == 0)
        {
            throw new InvalidOperationException(
                $"The first ladder level has a transform of {schedule.Levels[0].Length} points, more than the "
                + $"{maxLength} of a single block.");
        }

        return Math.Max(first, hostLevels);
    }

    // Uploads the host words into a device number of the same size
    private static GpuBigUInt CreateDeviceWords(GpuWorkspace workspace, uint[] words)
    {
        var device = new GpuBigUInt(workspace, words.Length);
        try
        {
            // No stream synchronization: see CreateBitRunConstant
            workspace.Provider.CopyHostToDevice(device.DevicePointer, words, words.Length, workspace.Stream);
        }
        catch
        {
            device.Dispose();
            throw;
        }

        return device;
    }

    // Writes the 2 words of the seed into the first words of y
    private static void WriteSeed(GpuWorkspace workspace, GpuBigUInt y, BigInteger seed)
    {
        var words = new uint[2];
        seed.WriteLimbs(words);
        workspace.Provider.CopyHostToDevice(y.DevicePointer, words, words.Length, workspace.Stream);
    }

    internal static void InverseSqrtMega(
        KernelAdvancedMathHandler handler,
        GpuWorkspace workspace,
        GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer,
        int marginWords,
        int actualBits,
        int iterations,
        bool correctsToFloor)
    {
        var n = targetOperand.NumWords;
        var marginBits = marginWords * 32;
        var maxOutWords = InverseSqrtMegaProductWords(n, marginWords);

        var shape = PrepareLaunchShape(
            workspace,
            NttWorkspaceBuffers.MegaKernelResidueCount32,
            maxOutWords,
            static () => GpuBigIntSqrtKernels.ResolveInverseSqrtNewtonRaphsonMegaKernel(),
            InverseSqrtKernelName);

        // 3 * 2^(2B): bits 2B and 2B + 1.
        using var constant3 = CreateBitRunConstant(workspace, 3 * n + 2 * marginWords,
            lowestBit: 2 * n * 32 + 2 * marginBits, bitCount: 2);

        using var xSquared = new GpuBigUInt(workspace, 2 * n + 2 * marginWords);
        using var axSquared = new GpuBigUInt(workspace, 3 * n + 2 * marginWords);
        using var diff = new GpuBigUInt(workspace, 3 * n + 2 * marginWords);
        using var nextXUnshifted = new GpuBigUInt(workspace, 4 * n + 3 * marginWords);
        using var nextXShifted = new GpuBigUInt(workspace, 4 * n + 3 * marginWords);

        // The kernel resolves carries in chunks of one launch block, so the block size also sizes the block carries.
        using var buffers = new NttWorkspaceBuffers(
            workspace, NttWorkspaceBuffers.MegaKernelResidueCount32, maxOutWords, maxOutWords, (int)shape.BlockDim,
            handler);
        using var carryBuffer = workspace.RentTemp(2); // long array for carry

        KernelAdvancedMathHandler.ThrowIfBlockCarriesTooSmall(buffers.BlockCarries.NumWords, maxOutWords,
            (int)shape.BlockDim);

        var ctx = BuildSqrtContext(targetOperand, resultBuffer, constant3, n, marginWords, actualBits, iterations,
            buffers, new SqrtScratch(xSquared, axSquared, diff, nextXUnshifted, nextXShifted, carryBuffer));
        ctx.CorrectionStatus = workspace.CorrectionStatusProxy;
        ctx.Dimensions.SkipsFloorCorrection = !correctsToFloor;

        LaunchInverseSqrtMegaKernel(
            workspace,
            in ctx,
            gridDimX: shape.GridDim, blockDimX: shape.BlockDim, sharedMemBytes: shape.SharedMemBytes);
        workspace.CorrectionStatus?.MarkPending();
    }

    internal static void ReciprocalMega(
        KernelAdvancedMathHandler handler,
        GpuWorkspace workspace,
        GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer,
        int iterations,
        int targetBits)
    {
        var n = targetOperand.NumWords;
        var resultWords = (targetBits + 31) / 32;
        var maxOutWords = ReciprocalMegaProductWords(n, targetBits);

        var shape = PrepareLaunchShape(
            workspace,
            NttWorkspaceBuffers.MegaKernelResidueCount32,
            maxOutWords,
            static () => GpuBigIntDivRemKernels.ResolveReciprocalNewtonRaphsonMegaKernel(),
            ReciprocalKernelName);

        // 2^(targetBits + 1), at least as wide as the product so subtraction reads no word past the end.
        using var constant = CreateBitRunConstant(workspace, n + 2 * resultWords, lowestBit: targetBits + 1,
            bitCount: 1);

        using var currentProduct = new GpuBigUInt(workspace, n + resultWords);
        using var diff = new GpuBigUInt(workspace, n + resultWords);
        using var nextIter = new GpuBigUInt(workspace, n + 2 * resultWords);

        // The kernel resolves carries in chunks of one launch block, so the block size also sizes the block carries.
        using var buffers = new NttWorkspaceBuffers(
            workspace, NttWorkspaceBuffers.MegaKernelResidueCount32, maxOutWords, maxOutWords, (int)shape.BlockDim,
            handler);
        using var carryBuffer = workspace.RentTemp(2);

        KernelAdvancedMathHandler.ThrowIfBlockCarriesTooSmall(buffers.BlockCarries.NumWords, maxOutWords,
            (int)shape.BlockDim);

        var ctx = BuildReciprocalContext(targetOperand, resultBuffer, constant, n, targetBits, iterations, buffers,
            currentProduct, diff, nextIter, carryBuffer);
        ctx.CorrectionStatus = workspace.CorrectionStatusProxy;

        LaunchReciprocalMegaKernel(
            workspace,
            in ctx,
            gridDimX: shape.GridDim, blockDimX: shape.BlockDim, sharedMemBytes: shape.SharedMemBytes);
        workspace.CorrectionStatus?.MarkPending();
    }

    /// <summary>
    /// Allocates a <paramref name="words"/>-word device number whose only set bits are the <paramref name="bitCount"/>
    /// bits from <paramref name="lowestBit"/> upward.
    /// </summary>
    private static GpuBigUInt CreateBitRunConstant(GpuWorkspace workspace, int words, int lowestBit, int bitCount)
    {
        var constant = new GpuBigUInt(workspace, words);
        var host = ArrayPool<uint>.Shared.Rent(words);
        try
        {
            Array.Clear(host, 0, words);
            for (var bit = lowestBit; bit < lowestBit + bitCount; bit++)
            {
                host[bit / 32] |= 1u << (bit % 32);
            }

            // No stream synchronization: a pageable host-to-device copy is staged before the call returns, so the
            // pooled host buffer may be returned immediately, and the kernels using the constant are ordered on the
            // same stream.
            workspace.Provider.CopyHostToDevice(constant.DevicePointer, host, words, workspace.Stream);
        }
        catch
        {
            constant.Dispose();
            throw;
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(host);
        }

        return constant;
    }

    // The most threads a block can have on any CUDA device, and so the largest block size the launcher can choose.
    internal const int MaxThreadsPerBlock = 1024;

    internal static uint ComputeMegaKernelSharedMemoryBytes(int transformLength)
    {
        var grid = GpuBigIntNttKernels.CreateNttGridContext(transformLength);
        var maxL = Math.Max(grid.N1, grid.N2);

        // ExecuteNttSharedRow holds rowsPerBatch rows: at most 2 * blockDim points (one thread per butterfly), or one
        // longer row. Sized for the largest block, so that the size does not depend on the block size chosen after it.
        var rowWords = Math.Max(2 * MaxThreadsPerBlock, maxL);
        return (uint)((rowWords + (rowWords >> 5)) * 4 + 256);
    }

    /// <summary>
    /// The grid size of a mega-kernel whose passes transform <paramref name="residueCount"/> residue columns of
    /// <paramref name="transformLength"/> points together: one block per <paramref name="blockDim"/> points, at least
    /// one per column (so that every column has a block of its own to start from), and at most one per multiprocessor.
    /// </summary>
    internal static uint ComputeClampedGridDim(
        int residueCount, int transformLength, uint blockDim, int deviceSmCount)
    {
        var points = (long)residueCount * transformLength;
        var gridDim = (uint)((points + blockDim - 1) / blockDim);
        if (gridDim < (uint)residueCount)
        {
            gridDim = (uint)residueCount;
        }

        var maxResidentBlocks = (uint)deviceSmCount;
        return gridDim > maxResidentBlocks ? maxResidentBlocks : gridDim;
    }

    internal static bool TryGetCachedDefaultBlockSize(
        IntPtr hfunc,
        int deviceOrdinal,
        uint sharedMemBytes,
        out int blockSize) =>
        CooperativeLaunchOccupancy.TryGetCachedBlockSize(hfunc, deviceOrdinal, sharedMemBytes, out blockSize);

    /// <summary>
    /// Looks up the largest fitting block size that <see cref="ResolveCooperativeBlockDim"/> chose for the mega-kernel
    /// of <paramref name="residueCount"/> residue columns for a product of <paramref name="requiredLen"/> words under
    /// the current
    /// <see cref="CandidateBlockSizesOverride"/>. When the override lists several candidates,
    /// <see cref="ChooseBlockDim"/> may still launch a smaller one.
    /// </summary>
    internal static bool TryGetCachedOverrideBlockSize(
        GpuWorkspace workspace,
        Func<IntPtr> resolveFunction,
        int residueCount,
        int requiredLen,
        out int blockSize)
    {
        var state = s_candidateBlockSizesOverride.Value;
        if (state is null)
        {
            blockSize = 0;
            return false;
        }

        using var scope = new GpuKernelLoader.CudaContextScope(workspace.IsolatedContext.Handle);
        var sharedMemBytes = ComputeMegaKernelSharedMemoryBytes(TransformLengthFor(residueCount, requiredLen));
        return state.BlockSizes.TryGetValue(OverrideKey(workspace, resolveFunction(), sharedMemBytes), out blockSize);
    }

    internal static uint ResolveCooperativeBlockDim(
        GpuWorkspace workspace,
        Func<IntPtr> resolveFunction,
        string kernelName,
        uint sharedMemBytes)
    {
        using var scope = new GpuKernelLoader.CudaContextScope(workspace.IsolatedContext.Handle);
        var hfunc = resolveFunction();
        var overrideState = s_candidateBlockSizesOverride.Value;
        if (overrideState is null)
        {
            return (uint)CooperativeLaunchOccupancy.GetOrChooseBlockSize(
                hfunc,
                workspace.DeviceOrdinal,
                sharedMemBytes,
                kernelName);
        }

        var key = OverrideKey(workspace, hfunc, sharedMemBytes);
        if (overrideState.BlockSizes.TryGetValue(key, out var cached))
        {
            return (uint)cached;
        }

        var chosen = CooperativeLaunchOccupancy.ChooseBlockSize(
            hfunc,
            workspace.DeviceOrdinal,
            sharedMemBytes,
            kernelName,
            overrideState.Candidates);
        overrideState.BlockSizes.TryAdd(key, chosen);
        return (uint)chosen;
    }

    /// <summary>
    /// The override cache key. Call it inside the workspace's context scope: it reads the current context.
    /// </summary>
    private static OverrideCacheKey OverrideKey(GpuWorkspace workspace, IntPtr hfunc, uint sharedMemBytes) =>
        (hfunc, CudaModuleCache.CurrentContextId, workspace.DeviceOrdinal, sharedMemBytes, CudaModuleCache.Generation);

    /// <summary>
    /// The widest product of the inverse square root mega-kernel, in words, for an operand of
    /// <paramref name="numberOfWords"/> words and <paramref name="marginWords"/> margin words.
    /// </summary>
    internal static int InverseSqrtMegaProductWords(int numberOfWords, int marginWords) =>
        4 * numberOfWords + 3 * marginWords;

    /// <summary>
    /// The widest product of the reciprocal mega-kernel, in words, for an operand of
    /// <paramref name="numberOfWords"/> words and <paramref name="targetBits"/> target precision bits.
    /// </summary>
    internal static int ReciprocalMegaProductWords(int numberOfWords, int targetBits) =>
        numberOfWords + 2 * ((targetBits + 31) / 32);

    /// <summary>
    /// The Barrett reciprocal target precision, in bits, used by the modular exponentiation mega-kernel for a modulus
    /// of <paramref name="numberOfWords"/> words.
    /// </summary>
    internal static int ModPowMegaTargetBits(int numberOfWords) =>
        3 * numberOfWords * 32 + 512;

    /// <summary>
    /// The widest product of the modular exponentiation mega-kernel, in words, for a modulus of
    /// <paramref name="numberOfWords"/> words and a Barrett reciprocal scaled to <paramref name="targetBits"/> bits.
    /// </summary>
    internal static int ModPowMegaProductWords(int numberOfWords, int targetBits) =>
        2 * numberOfWords + (targetBits + 31) / 32;

    /// <summary>
    /// The widest product of the modular exponentiation mega-kernel, in words, for a modulus of
    /// <paramref name="numberOfWords"/> words at the default Barrett reciprocal precision.
    /// </summary>
    internal static int ModPowMegaProductWords(int numberOfWords) =>
        ModPowMegaProductWords(numberOfWords, ModPowMegaTargetBits(numberOfWords));

    /// <summary>
    /// The most words a product of a mega-kernel can have. Both transform lengths stop at this size, which is also
    /// what the exactness of the 32-bit digits needs: <c>MaxProductWords * (2^32 - 1)^2</c> is below the product of
    /// the three NTT primes, so every coefficient of a product of at most this many words is recovered exactly.
    /// </summary>
    internal const int MaxProductWords = 1 << 24;

    /// <summary>
    /// The transform length of a mega-kernel that transforms <paramref name="residueCount"/> residue columns, for a
    /// product of <paramref name="requiredLen"/> words: <see cref="TransformLengthFor16"/> for
    /// <see cref="NttWorkspaceBuffers.MegaKernelResidueCount16"/> (modular exponentiation) and
    /// <see cref="TransformLengthFor32"/> for <see cref="NttWorkspaceBuffers.MegaKernelResidueCount32"/> (inverse
    /// square root and reciprocal).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="residueCount"/> is neither of the two.</exception>
    /// <exception cref="ArgumentException">The product has more than <see cref="MaxProductWords"/> words.</exception>
    internal static int TransformLengthFor(int residueCount, int requiredLen) => residueCount switch
    {
        NttWorkspaceBuffers.MegaKernelResidueCount16 => TransformLengthFor16(requiredLen),
        NttWorkspaceBuffers.MegaKernelResidueCount32 => TransformLengthFor32(requiredLen),
        _ => throw new ArgumentOutOfRangeException(
            nameof(residueCount),
            residueCount,
            $"A mega-kernel transforms {NttWorkspaceBuffers.MegaKernelResidueCount16} or " +
            $"{NttWorkspaceBuffers.MegaKernelResidueCount32} residue columns.")
    };

    /// <summary>
    /// The transform length for a product of <paramref name="requiredLen"/> words of 16-bit digits over two primes
    /// (the modular exponentiation mega-kernel): the power of two that holds its <c>2 * requiredLen</c> coefficients.
    /// </summary>
    /// <exception cref="ArgumentException">The product has more than <see cref="MaxProductWords"/> words.</exception>
    internal static int TransformLengthFor16(int requiredLen)
    {
        if (requiredLen > MaxProductWords)
        {
            throw new ArgumentException(
                $"NTT transform length exceeds the maximum supported limit of 2^25 ({MaxProductWords * 2} " +
                "elements, up to 2^23 words per operand) due to the 2-adicity limit (25) of the NTT primes. " +
                $"Required convolution words: {requiredLen}.",
                nameof(requiredLen));
        }

        var m = 1;
        while (m < requiredLen * 2)
        {
            m *= 2;
        }

        return m;
    }

    /// <summary>
    /// The transform length for a product of <paramref name="requiredLen"/> words of 32-bit digits over three primes
    /// (the inverse square root and reciprocal mega-kernels): the smallest power of two that holds its
    /// <paramref name="requiredLen"/> coefficients, and at least 2 (a transform of one point has no stage, and the row
    /// function shifts by one less than the base-2 logarithm of the row length).
    /// </summary>
    /// <exception cref="ArgumentException">The product has more than <see cref="MaxProductWords"/> words.</exception>
    internal static int TransformLengthFor32(int requiredLen)
    {
        if (requiredLen > MaxProductWords)
        {
            throw new ArgumentException(
                $"NTT transform length exceeds the maximum supported limit of 2^24 ({MaxProductWords} elements, " +
                "32-bit digits over three primes) of the mega-kernel products. " +
                $"Required convolution words: {requiredLen}.",
                nameof(requiredLen));
        }

        var m = 2;
        while (m < requiredLen)
        {
            m *= 2;
        }

        return m;
    }

    /// <summary>
    /// The block size of a cooperative mega-kernel for a transform of <paramref name="transformLength"/> points: the
    /// smallest candidate, at most <paramref name="largestFitting"/>, with which every block still transforms its rows
    /// in one batch (<c>transformLength &lt;= 2 * deviceSmCount * candidate</c>), or <paramref name="largestFitting"/>.
    /// </summary>
    internal static uint ChooseBlockDim(int transformLength, int deviceSmCount, uint largestFitting,
        ReadOnlySpan<int> candidates)
    {
        var chosen = largestFitting;
        foreach (var candidate in candidates)
        {
            if (candidate < chosen && transformLength <= 2L * deviceSmCount * candidate)
            {
                chosen = (uint)candidate;
            }
        }

        return chosen;
    }

    /// <summary>
    /// Cooperative launch dimensions of a mega-kernel: threads per block, grid blocks, and dynamic shared memory
    /// bytes.
    /// </summary>
    internal readonly record struct LaunchShape(uint BlockDim, uint GridDim, uint SharedMemBytes);

    /// <summary>
    /// Computes the dynamic shared memory size, block size (via <see cref="ChooseBlockDim"/>), and clamped grid size
    /// for launching a mega-kernel of <paramref name="residueCount"/> residue columns on a product of
    /// <paramref name="requiredLen"/> words.
    /// </summary>
    internal static LaunchShape PrepareLaunchShape(
        GpuWorkspace workspace,
        int residueCount,
        int requiredLen,
        Func<IntPtr> resolveFunction,
        string kernelName,
        int? smCount = null)
    {
        var effectiveSmCount = smCount ?? workspace.DeviceSmCount;
        var transformLength = TransformLengthFor(residueCount, requiredLen);
        var sharedMemBytes = ComputeMegaKernelSharedMemoryBytes(transformLength);
        var largestFitting = ResolveCooperativeBlockDim(workspace, resolveFunction, kernelName, sharedMemBytes);
        var overrideCandidates = CandidateBlockSizesOverride;
        ReadOnlySpan<int> candidates = overrideCandidates is null
            ? CooperativeBlockSize.DefaultCandidates
            : overrideCandidates;

        // A pass runs the residue columns one after the other, so a block holds the rows of one column at a time: the
        // block size rule sees the points of one column (measured: the rule on the points of both columns is no
        // faster), and only the grid counts the columns, with at least one block for each.
        var blockDim = ChooseBlockDim(transformLength, effectiveSmCount, largestFitting, candidates);
        var gridDim = ComputeClampedGridDim(residueCount, transformLength, blockDim, effectiveSmCount);
        return new LaunchShape(blockDim, gridDim, sharedMemBytes);
    }

    private static GpuBigIntSqrtKernels.AotContexts.NewtonRaphson BuildSqrtContext(
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, GpuBigUInt? constant3,
        int n, int marginWords, int actualBits, int iterations,
        in NttWorkspaceBuffers buffers, in SqrtScratch scratch)
    {
        return new GpuBigIntSqrtKernels.AotContexts.NewtonRaphson
        {
            Operands = new GpuBigIntSqrtKernels.AotContexts.Operand
            {
                TargetOperand = targetOperand.ToProxy(),
                ResultBuffer = resultBuffer.ToProxy(),
                Constant3 = constant3 is { } constant ? constant.ToProxy() : default
            },
            Dimensions = new GpuBigIntSqrtKernels.AotContexts.Dimension
            {
                NumberOfWords = n,
                MarginWords = marginWords,
                ActualBits = actualBits,
                MarginBits = 32 * marginWords,
                Iterations = iterations
            },
            Ntt = new GpuBigIntSqrtKernels.AotContexts.Ntt
            {
                TransformLength = buffers.TransformLength,
                ResidueCount = buffers.ResidueCount,
                InverseLength1 = buffers.InverseLength1,
                InverseLength2 = buffers.InverseLength2,
                InverseLength3 = buffers.InverseLength3,
                TwiddleFactors = new GpuBigIntSqrtKernels.AotContexts.TwiddleFactor
                {
                    Forward = buffers.Twiddle.Forward,
                    Inverse = buffers.Twiddle.Inverse
                }
            },
            Workspace = new GpuBigIntSqrtKernels.AotContexts.WorkspaceState
            {
                Iteration = new GpuBigIntSqrtKernels.AotContexts.IterationScratch
                {
                    XSquared = scratch.XSquared.ToProxy(),
                    AxSquared = scratch.AxSquared.ToProxy(),
                    Diff = scratch.Diff.ToProxy(),
                    NextXUnshifted = scratch.NextXUnshifted.ToProxy(),
                    NextXShifted = scratch.NextXShifted.ToProxy()
                },
                NttScratch = buffers.ToSqrtScratch()
            },
            CarryBuffer = new GSharpArrayProxy(scratch.CarryBuffer.DevicePointer, scratch.CarryBuffer.NumWords / 2)
        };
    }

    private static GpuBigIntDivRemKernels.AotContexts.NewtonRaphson BuildReciprocalContext(
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, GpuBigUInt constant,
        int n, int targetBits, int iterations,
        in NttWorkspaceBuffers buffers, GpuBigUInt currentProduct, GpuBigUInt diff,
        GpuBigUInt nextIter, GpuBigUInt carryBuffer)
    {
        return new GpuBigIntDivRemKernels.AotContexts.NewtonRaphson
        {
            Operands = new GpuBigIntDivRemKernels.AotContexts.Operand
            {
                TargetOperand = targetOperand.ToProxy(),
                ResultBuffer = resultBuffer.ToProxy(),
                Constant = constant.ToProxy()
            },
            Dimensions = new GpuBigIntDivRemKernels.AotContexts.Dimension
            {
                NumberOfWords = n,
                TargetBits = targetBits,
                Iterations = iterations
            },
            Ntt = new GpuBigIntDivRemKernels.AotContexts.Ntt
            {
                TransformLength = buffers.TransformLength,
                ResidueCount = buffers.ResidueCount,
                InverseLength1 = buffers.InverseLength1,
                InverseLength2 = buffers.InverseLength2,
                InverseLength3 = buffers.InverseLength3,
                TwiddleFactors = new GpuBigIntDivRemKernels.AotContexts.TwiddleFactor
                {
                    Forward = buffers.Twiddle.Forward,
                    Inverse = buffers.Twiddle.Inverse
                }
            },
            Workspace = new GpuBigIntDivRemKernels.AotContexts.WorkspaceState
            {
                Iteration = new GpuBigIntDivRemKernels.AotContexts.IterationScratch
                {
                    CurrentProduct = currentProduct.ToProxy(),
                    Diff = diff.ToProxy(),
                    NextIter = nextIter.ToProxy()
                },
                NttScratch = buffers.ToDivRemScratch()
            },
            CarryBuffer = new GSharpArrayProxy(carryBuffer.DevicePointer, carryBuffer.NumWords / 2)
        };
    }

    // CUDA warps execute 32 threads in lockstep (at most 32 warps per 1024-thread block).
    internal const int WarpSize = 32;

    internal static void LaunchInverseSqrtMegaKernel(
        GpuWorkspace workspace,
        in GpuBigIntSqrtKernels.AotContexts.NewtonRaphson ctx,
        uint gridDimX,
        uint blockDimX,
        uint sharedMemBytes)
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(
            ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32);
        workspace.RecordInverseSqrtMegaLaunchShape(blockDimX, gridDimX, sharedMemBytes);
        GpuBigIntSqrtKernels.LaunchInverseSqrtNewtonRaphsonMegaKernelPtr(
            ctx,
            gridDimX: gridDimX, blockDimX: blockDimX, sharedMemBytes: sharedMemBytes,
            hStream: workspace.Stream);
    }

    private static void LaunchInverseSqrtLadderMegaKernel(
        GpuWorkspace workspace,
        in GpuBigIntSqrtKernels.AotContexts.NewtonRaphson ctx,
        LaunchShape shape)
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(
            ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32);
        GpuBigIntSqrtKernels.LaunchInverseSqrtLadderMegaKernelPtr(
            ctx,
            gridDimX: shape.GridDim, blockDimX: shape.BlockDim, sharedMemBytes: shape.SharedMemBytes,
            hStream: workspace.Stream);
    }

    internal static void LaunchReciprocalMegaKernel(
        GpuWorkspace workspace,
        in GpuBigIntDivRemKernels.AotContexts.NewtonRaphson ctx,
        uint gridDimX,
        uint blockDimX,
        uint sharedMemBytes)
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(
            ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32);
        workspace.RecordReciprocalMegaLaunchShape(blockDimX, gridDimX, sharedMemBytes);
        GpuBigIntDivRemKernels.LaunchReciprocalNewtonRaphsonMegaKernelPtr(
            ctx,
            gridDimX: gridDimX, blockDimX: blockDimX, sharedMemBytes: sharedMemBytes,
            hStream: workspace.Stream);
    }

    private sealed class OverrideState(int[] candidates)
    {
        public int[] Candidates { get; } = candidates;

        public ConcurrentDictionary<OverrideCacheKey, int> BlockSizes { get; } = new();
    }
}
