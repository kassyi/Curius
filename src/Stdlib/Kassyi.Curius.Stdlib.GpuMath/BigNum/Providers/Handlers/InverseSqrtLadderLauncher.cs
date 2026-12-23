namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

using CooperativeLaunchShape = CooperativeMegaKernelLauncher.LaunchShape;

/// <summary>
/// Runs the precision-doubling ladder of the inverse square root: the short levels on the host, the others in one or
/// two launches of <see cref="GpuBigIntSqrtKernels.InverseSqrtLadderMegaKernel"/> on the workspace stream.
/// </summary>
internal static class InverseSqrtLadderLauncher
{
    private const string KernelName = "GpuBigIntSqrtKernels.InverseSqrtLadderMegaKernel";

    private static readonly AsyncLocal<int?> s_minWordsOverride = new();
    private static readonly AsyncLocal<int?> s_hostMaxLengthOverride = new();
    private static readonly AsyncLocal<int?> s_singleBlockMaxLengthOverride = new();
    private static readonly AsyncLocal<bool?> s_checkOverride = new();
    private static readonly AsyncLocal<GpuBigUInt?> s_traceOverride = new();

    /// <summary>
    /// The longest transform, in points, of a level of the inverse square root ladder that runs on the host: the
    /// levels of at most 255 words take less time in <see cref="BigInteger"/> than in a launch of the kernel. The
    /// longer levels run on the grid of the widest level.
    /// </summary>
    internal const int HostMaxLength = 512;

    /// <summary>
    /// The longest transform, in points, of a level of the inverse square root ladder that the launch of one block runs
    /// after the levels of the host; the levels above it run on the grid of the widest level. It is the host's longest
    /// transform, so that no level runs in one block by default.
    /// </summary>
    internal const int SingleBlockMaxLength = HostMaxLength;

    /// <summary>
    /// The fewest operand words at which the approximate inverse square root runs the precision-doubling ladder
    /// instead of the Newton-Raphson iterations. An operand of one word never runs it.
    /// </summary>
    internal const int MinWords = 2;

    /// <summary>
    /// Gets or sets the fewest operand words at which the approximate inverse square root runs the precision-doubling
    /// ladder instead of the Newton-Raphson iterations, for tests and measurements; null (the default) is
    /// <see cref="MinWords"/>, <see cref="int.MaxValue"/> never runs the ladder.
    /// </summary>
    internal static int? MinWordsOverride
    {
        get => s_minWordsOverride.Value;
        set => s_minWordsOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets the longest transform, in points, of a level that the ladder runs on the host, for tests and
    /// measurements; 0 runs every level on the device, null (the default) is <see cref="HostMaxLength"/>.
    /// </summary>
    internal static int? HostMaxLengthOverride
    {
        get => s_hostMaxLengthOverride.Value;
        set => s_hostMaxLengthOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets the longest transform, in points, that the launch of one block of the ladder runs, for tests and
    /// measurements; null (the default) is <see cref="SingleBlockMaxLength"/>.
    /// </summary>
    internal static int? SingleBlockMaxLengthOverride
    {
        get => s_singleBlockMaxLengthOverride.Value;
        set => s_singleBlockMaxLengthOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets whether the ladder checks the residual of every level on the device; null (the default) checks in
    /// a Debug build only.
    /// </summary>
    internal static bool? CheckOverride
    {
        get => s_checkOverride.Value;
        set => s_checkOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets the buffer that receives the seed (words 0 and 1) and then the <c>Y</c> of every level of the
    /// ladder, for tests; it needs <c>2 + sum of the level words</c> words. Null (the default) records nothing.
    /// </summary>
    internal static GpuBigUInt? TraceOverride
    {
        get => s_traceOverride.Value;
        set => s_traceOverride.Value = value;
    }

    private static bool IsDebugBuild =>
#if DEBUG
        true;
#else
        false;
#endif

    /// <summary>
    /// The inverse square root of <paramref name="targetOperand"/> by the precision-doubling ladder: the result of
    /// the approximate Newton-Raphson kernel (never above <c>floor(2^B / sqrt(a))</c>, within
    /// <see cref="GpuBigIntDivRem.ApproximateInverseSqrtMaxError"/> below it), from the two-word
    /// <paramref name="seed"/>. The levels whose transforms fit <see cref="HostMaxLength"/> points run on the host,
    /// the levels up to <see cref="SingleBlockMaxLength"/> points after them in one launch of one block, and the
    /// others in a launch of the widest level's shape, on the same stream with no wait between the launches. A ladder
    /// whose levels all run on the host launches nothing.
    /// </summary>
    /// <param name="handler">The provider handler that owns the transform tables.</param>
    /// <param name="workspace">The GPU workspace.</param>
    /// <param name="targetOperand">The operand <c>a</c> of <c>h</c> words.</param>
    /// <param name="resultBuffer">Receives the result.</param>
    /// <param name="schedule">The levels of the ladder of <paramref name="targetOperand"/>, built once by the
    /// caller.</param>
    /// <param name="marginWords">The extra words of precision above the operand size.</param>
    /// <param name="seed">The first <c>Y</c> of two words.</param>
    /// <param name="topWords">The top words of the operand, lowest word first, when the caller has read them already;
    /// the launcher reads the words that the host levels need from the device when they are fewer.</param>
    internal static void Run(
        KernelAdvancedMathHandler handler,
        GpuWorkspace workspace,
        GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer,
        InverseSqrtLadderSchedule schedule,
        int marginWords,
        BigInteger seed,
        ReadOnlySpan<uint> topWords = default)
    {
        var plan = PlanLaunches(workspace, schedule, HostLevelCount(schedule));
        var trace = TraceOverride;
        ThrowIfTraceTooSmall(trace, plan);
        var topNeeded = InverseSqrtLadderHostLevels.TopWordCount(schedule, plan.HostLevels);
        uint[]? rented = null;
        try
        {
            var top = topWords;
            if (top.Length < topNeeded)
            {
                rented = ArrayPool<uint>.Shared.Rent(topNeeded);
                top = ReadTopWords(workspace, targetOperand, rented, topNeeded);
            }

            var input = new HostInput(seed, top, CheckOverride ?? IsDebugBuild, trace);
            if (plan.HostLevels == schedule.LevelCount)
            {
                RunOnHost(workspace, resultBuffer, plan, input);
            }
            else
            {
                RunWithLaunches(handler, workspace, targetOperand, resultBuffer, plan, marginWords, input);
            }
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<uint>.Shared.Return(rented);
            }
        }
    }

    /// <summary>
    /// The levels of <paramref name="schedule"/> that run on the host: those at the start of the ladder whose transform
    /// has at most <see cref="HostMaxLength"/> points (the lengths never decrease, so they are one run from the first
    /// level).
    /// </summary>
    /// <param name="schedule">The levels.</param>
    /// <returns>The number of host levels, from 0 to the level count.</returns>
    internal static int HostLevelCount(InverseSqrtLadderSchedule schedule) =>
        CountLevelsUpTo(schedule, HostMaxLengthOverride ?? HostMaxLength);

    /// <summary>
    /// The top words of an operand that the ladder reads on the host: the words of the deepest host level's
    /// <c>A_k</c>, and at least the three that the seed takes its leading 64 bits from (the two of a two-word operand).
    /// </summary>
    /// <param name="schedule">The levels of the ladder.</param>
    /// <returns>The words to read.</returns>
    internal static int TopWordCount(InverseSqrtLadderSchedule schedule)
    {
        var operandWords = schedule.Levels[0].AFirstWord + schedule.Levels[0].AWords;
        var hostWords = InverseSqrtLadderHostLevels.TopWordCount(schedule, HostLevelCount(schedule));
        return Math.Max(Math.Min(operandWords, 3), hostWords);
    }

    /// <summary>
    /// The top words of an operand of <paramref name="operandWords"/> words that the ladder reads on the host; see
    /// <see cref="TopWordCount(InverseSqrtLadderSchedule)"/>.
    /// </summary>
    /// <param name="operandWords">The words <c>h</c> of the operand.</param>
    /// <param name="marginWords">The margin words.</param>
    /// <returns>The words to read.</returns>
    internal static int TopWordCount(int operandWords, int marginWords) =>
        TopWordCount(InverseSqrtLadderSchedule.Build(operandWords, marginWords));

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
    internal sealed record LaunchPlan(
        InverseSqrtLadderSchedule Schedule,
        int HostLevels,
        int FirstFullLevel,
        CooperativeLaunchShape? SingleBlockShape,
        CooperativeLaunchShape? FullShape,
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

    /// <summary>
    /// Splits the levels into the host's, the launch of one block and the launch of the widest shape, and sizes what
    /// the launches need; a ladder with no level left for a launch gets no shape for it.
    /// </summary>
    /// <param name="workspace">The GPU workspace.</param>
    /// <param name="schedule">The levels.</param>
    /// <param name="hostLevels">The number of levels that run on the host.</param>
    /// <returns>The plan.</returns>
    internal static LaunchPlan PlanLaunches(
        GpuWorkspace workspace, InverseSqrtLadderSchedule schedule, int hostLevels)
    {
        var singleBlockMaxLength = SingleBlockMaxLengthOverride ?? SingleBlockMaxLength;
        var firstFullLevel = FirstLevelAbove(schedule, singleBlockMaxLength, hostLevels);
        var layout = TraceLayout.Of(schedule, hostLevels, firstFullLevel);
        return new LaunchPlan(
            schedule, hostLevels, firstFullLevel,
            SingleBlockShape(workspace, schedule, hostLevels, firstFullLevel),
            FullShape(workspace, schedule, firstFullLevel),
            layout.TraceWords, layout.SingleBlockOffset, layout.FullOffset,
            ProductWords(schedule.Levels[^1]), layout.MaxDw);
    }

    // The levels from the host's to the break take one block; null when none is left for it
    private static CooperativeLaunchShape? SingleBlockShape(
        GpuWorkspace workspace, InverseSqrtLadderSchedule schedule, int hostLevels, int firstFullLevel) =>
        firstFullLevel > hostLevels
            ? CooperativeMegaKernelLauncher.PrepareLaunchShape(
                workspace,
                NttWorkspaceBuffers.MegaKernelResidueCount32,
                ProductWords(schedule.Levels[firstFullLevel - 1]),
                static () => GpuBigIntSqrtKernels.ResolveInverseSqrtLadderMegaKernel(),
                KernelName,
                smCount: 1)
            : null;

    // The levels above the break take the widest level's shape; null when the ladder ends below it
    private static CooperativeLaunchShape? FullShape(
        GpuWorkspace workspace, InverseSqrtLadderSchedule schedule, int firstFullLevel) =>
        firstFullLevel < schedule.LevelCount
            ? CooperativeMegaKernelLauncher.PrepareLaunchShape(
                workspace,
                NttWorkspaceBuffers.MegaKernelResidueCount32,
                ProductWords(schedule.Levels[^1]),
                static () => GpuBigIntSqrtKernels.ResolveInverseSqrtLadderMegaKernel(),
                KernelName)
            : null;

    // The words of the trace and the widest correction: the seed is words 0 and 1 of the trace, and each launch starts
    // after the levels before it
    private readonly record struct TraceLayout(int TraceWords, int SingleBlockOffset, int FullOffset, int MaxDw)
    {
        public static TraceLayout Of(InverseSqrtLadderSchedule schedule, int hostLevels, int firstFullLevel)
        {
            var maxDw = 0;
            var traceWords = 2;
            var singleBlockOffset = 2;
            var fullOffset = 2;
            for (var i = 0; i < schedule.LevelCount; i++)
            {
                if (i == hostLevels)
                {
                    singleBlockOffset = traceWords;
                }

                if (i == firstFullLevel)
                {
                    fullOffset = traceWords;
                }

                maxDw = Math.Max(maxDw, schedule.Levels[i].Dw);
                traceWords += schedule.Levels[i].P;
            }

            // A ladder that runs on the host to its end has no launch to start at the end of the host's words
            if (hostLevels == schedule.LevelCount)
            {
                singleBlockOffset = traceWords;
            }

            return new TraceLayout(traceWords, singleBlockOffset, fullOffset, maxDw);
        }
    }

    // What the levels on the host take: the seed, the top words of the operand, the residual check and the trace
    private readonly ref struct HostInput(
        BigInteger seed, ReadOnlySpan<uint> top, bool checksResidual, GpuBigUInt? trace)
    {
        public BigInteger Seed { get; } = seed;

        public ReadOnlySpan<uint> Top { get; } = top;

        public bool ChecksResidual { get; } = checksResidual;

        public GpuBigUInt? Trace { get; } = trace;
    }

    private static void ThrowIfTraceTooSmall(GpuBigUInt? trace, LaunchPlan plan)
    {
        if (trace is { } traceBuffer && traceBuffer.NumWords < plan.TraceWords)
        {
            throw new ArgumentException(
                $"The ladder trace needs {plan.TraceWords} words for {plan.Schedule.LevelCount} levels, but the "
                + $"buffer has {traceBuffer.NumWords}.");
        }
    }

    // Reads the top words of the operand into the array: one copy and the wait of the stream
    private static ReadOnlySpan<uint> ReadTopWords(GpuWorkspace workspace, GpuBigUInt operand, uint[] words, int count)
    {
        var firstWord = operand.NumWords - count;
        workspace.Provider.CopyDeviceToHost(
            words, operand.Handle.Slice(firstWord, count).DevicePointer, count, workspace.OperationStream);
        return words.AsSpan(0, count);
    }

    // The levels on the host, with the host's trace copied to the device trace
    private static BigInteger RunHostLevels(GpuWorkspace workspace, LaunchPlan plan, in HostInput input)
    {
        // The seed and the host levels' words of the trace, which the kernel does not write for these levels
        var hostTrace = input.Trace is null ? null : new uint[plan.SingleBlockTraceOffset];
        var outcome = InverseSqrtLadderHostLevels.Run(
            plan.Schedule, input.Seed, input.Top, plan.HostLevels, input.ChecksResidual, hostTrace);
        if (input.Trace is { } traceBuffer && hostTrace is not null)
        {
            workspace.Provider.CopyHostToDevice(
                traceBuffer.DevicePointer, hostTrace, hostTrace.Length, workspace.OperationStream);
        }

        if (outcome.ResidualOutOfRange)
        {
            // The same failure as the check of the kernel, reported at the next read of the stream
            workspace.CorrectionStatus?.ReportHostFailure(GpuBigIntDivRemKernels.InverseSqrtLadderResidualOutOfRange);
        }

        return outcome.Y;
    }

    // Every level on the host: the result is the last level's Y shifted, written in one copy; nothing is launched
    private static void RunOnHost(GpuWorkspace workspace, GpuBigUInt resultBuffer, LaunchPlan plan, in HostInput input)
    {
        var y = RunHostLevels(workspace, plan, input);
        WriteWords(workspace, resultBuffer.DevicePointer, y >> plan.Schedule.OutShift, resultBuffer.NumWords);
        workspace.RecordInverseSqrtLadderLaunchShapes(null, null, plan.HostLevels);
        workspace.CountInverseSqrtLadder();
    }

    // The host's levels, if any, then the launches of the device with their buffers
    private static void RunWithLaunches(
        KernelAdvancedMathHandler handler,
        GpuWorkspace workspace,
        GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer,
        LaunchPlan plan,
        int marginWords,
        in HostInput input)
    {
        using var buffers = new NttWorkspaceBuffers(
            workspace, NttWorkspaceBuffers.MegaKernelResidueCount32, plan.MaxProductWords, plan.MaxProductWords,
            plan.CarryChunkSize, handler);
        plan.ThrowIfBlockCarriesTooSmall(buffers.BlockCarries.NumWords);

        using var levelTable = CreateDeviceWords(
            workspace, InverseSqrtLadderTable.Create(plan.Schedule, buffers.TransformLength, input.ChecksResidual));
        using var scratch = InverseSqrtLadderScratch.Create(
            workspace, plan.MaxProductWords, plan.MaxDw, plan.Schedule.Levels[^1].P);
        UploadFirstY(workspace, plan, scratch, input);
        var ctx = BuildContext(targetOperand, resultBuffer, marginWords, buffers, scratch, levelTable, input.Trace);
        LaunchLevels(workspace, plan, ref ctx);
        workspace.RecordInverseSqrtLadderLaunchShapes(plan.SingleBlockShape, plan.FullShape, plan.HostLevels);
        workspace.CountInverseSqrtLadder();
    }

    // The Y that the first launch reads: the seed, or the Y of the last host level in the buffer that the parity of its
    // index says
    private static void UploadFirstY(
        GpuWorkspace workspace, LaunchPlan plan, InverseSqrtLadderScratch scratch, in HostInput input)
    {
        if (plan.HostLevels == 0)
        {
            WriteWords(workspace, scratch.YEven.DevicePointer, input.Seed, 2);
            return;
        }

        var y = RunHostLevels(workspace, plan, input);
        var yBuffer = (plan.HostLevels & 1) == 0 ? scratch.YEven : scratch.YOdd;
        WriteWords(workspace, yBuffer.DevicePointer, y, plan.Schedule.Levels[plan.HostLevels - 1].P);
    }

    private static GpuBigIntSqrtKernels.AotContexts.NewtonRaphson BuildContext(
        GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer,
        int marginWords,
        in NttWorkspaceBuffers buffers,
        InverseSqrtLadderScratch scratch,
        GpuBigUInt levelTable,
        GpuBigUInt? trace)
    {
        var h = targetOperand.NumWords;
        var ctx = CooperativeMegaKernelLauncher.BuildSqrtContext(
            new GpuBigIntSqrtKernels.AotContexts.Operand
            {
                TargetOperand = targetOperand.ToProxy(),
                ResultBuffer = resultBuffer.ToProxy()
            },
            new GpuBigIntSqrtKernels.AotContexts.Dimension
            {
                NumberOfWords = h,
                MarginWords = marginWords,
                ActualBits = 32 * h,
                MarginBits = 32 * marginWords
            },
            scratch.ToSqrtScratch(),
            in buffers);
        ctx.CorrectionStatus = targetOperand.Workspace.CorrectionStatusProxy;
        ctx.LadderLevels = levelTable.ToProxy();
        if (trace is { } tracePointer)
        {
            ctx.LadderTrace = tracePointer.ToProxy();
        }

        return ctx;
    }

    // The launch of one block over the levels after the host's, then the launch of the widest level's shape over the
    // rest; the trace of each starts after the levels before it
    private static void LaunchLevels(
        GpuWorkspace workspace, LaunchPlan plan, ref GpuBigIntSqrtKernels.AotContexts.NewtonRaphson ctx)
    {
        if (plan.SingleBlockShape is { } singleBlock)
        {
            ctx.Dimensions.LadderFirstLevel = plan.HostLevels;
            ctx.Dimensions.LadderLevelEnd = plan.FirstFullLevel;
            ctx.Dimensions.LadderTraceOffset = plan.SingleBlockTraceOffset;
            LaunchKernel(workspace, in ctx, singleBlock);

            // The first launch may have reported a residual out of range: the next read must check the status even when
            // the second launch's submission throws.
            workspace.CorrectionStatus?.MarkPending();
        }

        if (plan.FullShape is { } fullLaunch)
        {
            ctx.Dimensions.LadderFirstLevel = plan.FirstFullLevel;
            ctx.Dimensions.LadderLevelEnd = plan.Schedule.LevelCount;
            ctx.Dimensions.LadderTraceOffset = plan.FullTraceOffset;
            LaunchKernel(workspace, in ctx, fullLaunch);
            workspace.CorrectionStatus?.MarkPending();
        }
    }

    private static void LaunchKernel(
        GpuWorkspace workspace,
        in GpuBigIntSqrtKernels.AotContexts.NewtonRaphson ctx,
        CooperativeLaunchShape shape)
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(
            ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32);
        GpuBigIntSqrtKernels.LaunchInverseSqrtLadderMegaKernelPtr(
            ctx,
            gridDimX: shape.GridDim, blockDimX: shape.BlockDim, sharedMemBytes: shape.SharedMemBytes,
            hStream: workspace.OperationStream);
    }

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
            // No stream synchronization: the copy of pageable memory has taken the words when it returns
            workspace.Provider.CopyHostToDevice(device.DevicePointer, words, words.Length, workspace.OperationStream);
        }
        catch
        {
            device.Dispose();
            throw;
        }

        return device;
    }

    // Writes the low count words of value to the device; the host words come from the pool, and the copy of pageable
    // memory has taken them when it returns
    private static void WriteWords(GpuWorkspace workspace, IntPtr devicePointer, BigInteger value, int count)
    {
        var words = ArrayPool<uint>.Shared.Rent(count);
        try
        {
            value.WriteLimbs(words.AsSpan(0, count));
            workspace.Provider.CopyHostToDevice(devicePointer, words, count, workspace.OperationStream);
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(words);
        }
    }
}
