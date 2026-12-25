namespace Kassyi.Curius.Compiler.Marshaling;

using static CuriusInternalNames.Launcher;

/// <summary>
/// Emits the managed fallback of the CPU launcher, which runs the kernel's C# state machine thread by thread when the
/// native kernel library is not used (<c>CpuKernelLoader.ShouldUseManagedExecution</c>).
/// </summary>
/// <remarks>
/// The managed launcher has the shape of the native one (HostLauncherTranspiler), one method per generated loop:
/// WriteManagedGridLoop (the launch; a cooperative kernel repeats WriteManagedGridPhase) &gt; WriteManagedBlockLoop
/// (blocks) &gt; WriteManagedBlock &gt; WriteManagedBarrierRounds (rounds between barriers) &gt;
/// WriteManagedThreadStep (one thread).
/// <para>
/// A block runs to its end before the next one starts, so the launch keeps the contexts of one block, which every block
/// takes as if they were new (WriteManagedContextReset), and the memory of the contexts does not depend on the grid
/// (#1443). The blocks of a cooperative kernel all wait for each other at a grid sync, so that launch keeps the
/// contexts of the whole grid and runs it in phases.
/// </para>
/// <para>
/// An exception ends the step of its thread only: the thread has finished, the other threads of the launch run on, as
/// on the GPU, where the failing thread exits, and the launch throws the first exception at its end. A cooperative
/// launch ends at the grid sync after the exception, as the GPU lets the waiters leave its grid barrier.
/// </para>
/// </remarks>
internal static class ManagedFallbackEmitter
{
    // The pointer to the context array that an unsafe context's launch pins once for the whole launch
    private const string PinnedContexts = "__curius_pinned_contexts";

    private const string ExceptionDispatchInfo = "global::System.Runtime.ExceptionServices.ExceptionDispatchInfo";

    // The context of the thread being stepped, in the contexts of its block, and through the pinned pointer (unsafe
    // contexts)
    private const string BlockContext = $"{Contexts}[{ThreadLoopIndex}]";
    private const string PinnedBlockContext = $"{PinnedContexts}[{ThreadLoopIndex}]";

    // The same in the contexts of the grid (cooperative kernels)
    private const string GridContext = $"{Contexts}[{LinearThreadIndex}]";
    private const string PinnedGridContext = $"{PinnedContexts}[{LinearThreadIndex}]";

    private static string GetContextSlot(in KernelHostModel kernel) =>
        (kernel.IsCooperative, kernel.IsUnsafeContext) switch
        {
            (true, true) => PinnedGridContext,
            (true, false) => GridContext,
            (false, true) => PinnedBlockContext,
            (false, false) => BlockContext
        };

    // The index of the thread being stepped in the context array and in the arrays of the waits
    private static string GetSlotIndex(in KernelHostModel kernel) =>
        kernel.IsCooperative ? LinearThreadIndex : ThreadLoopIndex;

    /// <summary>
    /// Emits <c>if (CpuKernelLoader.ShouldUseManagedExecution(&lt;module path&gt;))
    /// { &lt;run the grid&gt;; return; }</c>, where the path is the one of the module context class
    /// (<see cref="CpuHostLaunchEmitter.ModulePathExpression"/>).
    /// </summary>
    public static void WriteManagedExecutionFallback(SourceWriter writer, in KernelHostModel kernel,
        in ArraySharingPlan sharing, bool useStack = false)
    {
        writer.AppendLine(
            "if (global::Kassyi.Curius.Runtime.Aot.CpuKernelLoader.ShouldUseManagedExecution(" +
            $"{CpuHostLaunchEmitter.ModulePathExpression}))");
        using (writer.Scope())
        {
            // [WHY] The managed kernel assigns the caller's variable itself, as in C#: an out array that it never
            // assigns keeps the value it had
            ArrayReferenceWriteBack.WriteOutArraysRestored(writer, kernel);
            if (kernel.ManagedMode is ManagedKernelMode.Unavailable or ManagedKernelMode.Stopped)
            {
                writer.AppendLine(
                    $"throw new global::System.NotSupportedException({Literal(kernel.ManagedUnavailableReason)});");
                return;
            }

            if (!WriteManagedReferences(writer, sharing))
            {
                WriteManagedRun(writer, kernel, sharing, useStack);
                return;
            }

            writer.AppendLine("try");
            using (writer.Scope())
            {
                WriteManagedRun(writer, kernel, sharing, useStack);
            }

            writer.AppendLine("finally");
            using (writer.Scope())
            {
                WriteManagedReferencesBack(writer, sharing);
            }
        }
    }

    // The run of the kernel in the way that its managed mode asks for, and the return from the launcher
    private static void WriteManagedRun(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan sharing,
        bool useStack)
    {
        if (kernel.ManagedMode == ManagedKernelMode.UserMethod)
        {
            WriteUserMethodRun(writer, kernel, sharing);
            return;
        }

        if (useStack)
        {
            ManagedStackLaunchEmitter.Write(writer, kernel, sharing);
            return;
        }

        WriteManagedContextAllocation(writer, kernel);
        WriteManagedGrid(writer, kernel, sharing);
        AutoResultEmitter.WriteReturn(writer, kernel);
        if (!kernel.ReturnsValue)
        {
            writer.AppendLine("return;");
        }
    }

    // ref <type> __curius_managed_ref_<n> =
    //     ref (Unsafe.AreSame(ref <name>, ref <struct>.<path>) ? ref <local of the struct>.<path> : ref (... : ref <name>));
    // <type> __curius_managed_before_<n> = __curius_managed_ref_<n>;
    // [WHY] In C# the ref array and the field of the in struct are one variable. The managed kernel reads the struct
    // from the copy of its group, so it must assign the field of that copy; the native kernel does the same with the
    // slot of the field (ArrayReferenceWriteBack.CpuFieldSlot)
    private static bool WriteManagedReferences(SourceWriter writer, in ArraySharingPlan sharing)
    {
        var any = false;
        for (var i = 0; i < sharing.Parameters.Length; i++)
        {
            if (!sharing.TakesManagedReference(i))
            {
                continue;
            }

            any = true;
            var shape = sharing.Parameters[i];
            var local = KernelHostNames.GetLocal(LauncherLocal.ManagedReference, shape);
            writer.Append($"ref {shape.TypeName} {local} = ");
            var conditions = 0;
            foreach (var alias in shape.StructFieldAliases)
            {
                if (!sharing.TakesInReferenceGroupCopy(alias.StructOrdinal))
                {
                    continue;
                }

                var holder = sharing.Parameters[alias.StructOrdinal];
                var copy = KernelHostNames.GetLocal(LauncherLocal.AliasReference, holder);
                var field = alias.HostVariable($"{HostTypeNames.Unsafe}.AsRef(in {copy})");
                // Each branch of a ref conditional is a ref itself, a nested one included (CS8326)
                writer.Append($"ref ({HostTypeNames.Unsafe}.AreSame(ref {shape.Identifier}, " +
                              $"ref {ArrayReferenceWriteBack.HostFieldVariable(holder, alias)}) ? ref {field} : ");
                conditions++;
            }

            writer.AppendLine($"ref {shape.Identifier}{new string(')', conditions)};");
            var before = KernelHostNames.GetLocal(LauncherLocal.ManagedReferenceBefore, shape);
            writer.AppendLine($"{shape.TypeName} {before} = {local};");
        }

        return any;
    }

    // if (!EqualityComparer<<type>>.Default.Equals(<ref local>, <before>)) <name> = <ref local>;
    // [WHY] Only what the kernel assigned: the field of a copy may start with a copy of the caller's empty array. The
    // comparer compares the references of arrays and the memory of views
    private static void WriteManagedReferencesBack(SourceWriter writer, in ArraySharingPlan sharing)
    {
        for (var i = 0; i < sharing.Parameters.Length; i++)
        {
            if (!sharing.TakesManagedReference(i))
            {
                continue;
            }

            var shape = sharing.Parameters[i];
            var local = KernelHostNames.GetLocal(LauncherLocal.ManagedReference, shape);
            var before = KernelHostNames.GetLocal(LauncherLocal.ManagedReferenceBefore, shape);
            writer.Append($"if (!global::System.Collections.Generic.EqualityComparer<{shape.TypeName}>.Default");
            writer.AppendLine($".Equals({local}, {before})) {shape.Identifier} = {local};");
        }
    }

    // The body names a file-local type, so there is no copy: the user's method runs one GPU thread after another as in
    // the C# execution, on the arguments after the copies that the launcher made (CURI0119). A kernel that the C#
    // execution cannot run (a ref struct parameter) throws
    private static void WriteUserMethodRun(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan sharing)
    {
        var plan = CSharpExecutionPlan.Create(kernel, isDevicePtr: false).WithCpuInReferenceCopies(sharing);
        if (plan.CannotRunReason is { } reason)
        {
            writer.AppendLine("throw new global::System.NotSupportedException(" +
                              Literal($"{kernel.Name} cannot run on the managed path of the CPU dialect: its body " +
                                      "names a file-local type, which no generated copy can name, and the C# " +
                                      $"execution cannot run it: {reason}.") + ");");
            return;
        }

        CSharpExecutionEmitter.WriteBranchBody(writer, plan, asManagedFallback: true);
    }

    private static string Literal(string? value) => SymbolDisplay.FormatLiteral(value ?? string.Empty, quote: true);

    // The arrays of the contexts and of the barrier waits: of one block, or of the grid for a cooperative kernel
    private static void WriteManagedContextAllocation(SourceWriter writer, in KernelHostModel kernel)
    {
        if (kernel.IsCooperative)
        {
            // The contexts of the grid live in one array, which bounds the threads of a cooperative launch on this path
            LaunchLimitEmitter.WriteCooperativeCounts(writer, kernel);
        }

        writer.AppendLine($"int {ThreadsPerBlock} = (int)(blockDimX * blockDimY * blockDimZ);");
        var count = kernel.IsCooperative ? ContextCount : ThreadsPerBlock;
        writer.AppendLine($"{kernel.ContextName}[] {Contexts} = new {kernel.ContextName}[{count}];");
        if (kernel.IsCooperative)
        {
            WriteManagedContextCreation(writer, kernel);
        }

        // A thread that stopped at a block barrier waits there until every thread of its block that has not finished
        // waits too; in a cooperative kernel, a thread that reached the grid sync waits until the next grid phase (#664)
        writer.AppendLine($"bool[] {ThreadAtBlockBarrier} = new bool[{Contexts}.Length];");
        if (kernel.IsCooperative)
        {
            writer.AppendLine($"bool[] {ThreadAtGridSync} = new bool[{Contexts}.Length];");
        }
    }

    // Array.Clear(__curius_contexts);  (an unsafe context)  or  <the creation of every context>
    // Array.Clear(__curius_thread_at_block_barrier);
    // [WHY] The block starts on contexts that the block before it left finished, some of them inside a device function that
    // threw or with fewer visits of a warp collective than others. Each block gets contexts as new ones are, so that
    // nothing of an earlier block can be seen; a list of the fields to reset would miss the next one added. A context
    // is a new object for every thread of the grid, as when the launch kept them all, but only a block of them is live
    private static void WriteManagedContextReset(SourceWriter writer, in KernelHostModel kernel)
    {
        writer.AppendLineIf(kernel.IsUnsafeContext, $"global::System.Array.Clear({Contexts});");
        WriteManagedContextCreation(writer, kernel);
        writer.AppendLine($"global::System.Array.Clear({ThreadAtBlockBarrier});");
    }

    // A new context for every element of the array, and the numbers of its frames
    private static void WriteManagedContextCreation(SourceWriter writer, in KernelHostModel kernel)
    {
        // An unsafe context is a struct, so the array already holds one per thread
        if (!kernel.IsUnsafeContext)
        {
            writer.AppendLine($"for (int {ContextIndex} = 0; {ContextIndex} < {Contexts}.Length; {ContextIndex}++)");
            using (writer.Scope())
            {
                writer.AppendLine($"{Contexts}[{ContextIndex}] = new {kernel.ContextName}();");
            }
        }

        if (kernel.ReachesWarpShuffle)
        {
            // The frames of every thread get the same numbers, which tell the paths through device functions apart at a
            // warp collective (#1468)
            writer.AppendLine($"for (int {ContextIndex} = 0; {ContextIndex} < {Contexts}.Length; {ContextIndex}++)");
            using (writer.Scope())
            {
                writer.AppendLine(
                    $"{Contexts}[{ContextIndex}].{CuriusInternalNames.StateMachine.NumberWarpPaths}(0u);");
            }
        }
    }

    // [fixed (<element>* __curius_race_pin_<n> = <data>)...] { [<ranges>] <initialize the grid> <grid loop> }
    // [WHY] The data of the array, span and reference arguments is pinned from before the grid starts until it ends, so
    // that the race detector can key its records by address; the ranges are handed over where the grid is initialized
    private static void WriteManagedGrid(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan sharing)
    {
        var ranges = ManagedRaceRangeEmitter.ForStateMachine(kernel, sharing);
        ManagedRaceRangeEmitter.WritePins(writer, ranges);
        using (ranges.IsEmpty ? default : writer.Scope())
        {
            if (!ranges.IsEmpty)
            {
                ManagedRaceRangeEmitter.WriteRangesLocal(writer, ranges);
            }

            // A cooperative kernel's blocks run in grid phases and keep their dynamic shared memory for the grid; the
            // blocks of any other kernel run to their end one after another and use one array in turn
            var cooperativeLiteral = kernel.IsCooperative ? "true" : "false";
            var rangesArgument = ranges.IsEmpty ? string.Empty : $", {CuriusInternalNames.RaceAccess.Ranges}";
            writer.AppendLine(
                $"{ManagedNames.Context}.InitializeGrid({GetBlockCount(kernel)}, sharedMemBytes, {cooperativeLiteral}" +
                $"{rangesArgument});");
            WriteManagedGridLoop(writer, kernel, sharing);
        }
    }

    // The number of blocks: an int for a cooperative kernel, whose contexts fit in one array, else counted in 64 bits
    private static string GetBlockCount(in KernelHostModel kernel) =>
        kernel.IsCooperative ? TotalBlocks : GridBlockCount;

    // [fixed (<context>* __curius_pinned_contexts = __curius_contexts)] { <grid loop> }
    private static void WriteManagedGridLoop(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan sharing)
    {
        if (kernel.IsUnsafeContext)
        {
            writer.AppendLine($"fixed ({kernel.ContextName}* {PinnedContexts} = {Contexts})");
            using (writer.Scope())
            {
                WriteManagedGridLoopBody(writer, kernel, sharing);
            }
        }
        else
        {
            WriteManagedGridLoopBody(writer, kernel, sharing);
        }
    }

    // ExceptionDispatchInfo? __curius_first_failure = null; try { <every block> } catch (Exception) when (<a thread
    // failed>) { <throw the first> } finally { EndGrid(); } __curius_first_failure?.Throw();
    // Cooperative: bool __curius_any_grid_active = true; try { while (__curius_any_grid_active) { <grid phase> } } ...
    private static void WriteManagedGridLoopBody(SourceWriter writer, in KernelHostModel kernel,
        in ArraySharingPlan sharing)
    {
        writer.AppendLine($"{ExceptionDispatchInfo}? {FirstFailure} = null;");
        writer.AppendLineIf(kernel.IsCooperative, $"bool {AnyGridActive} = true;");
        // The dynamic shared memory of the blocks lives for one grid (#544), also when a step throws
        writer.AppendLine("try");
        using (writer.Scope())
        {
            if (kernel.IsCooperative)
            {
                // Each pass runs every block until its threads reach Gpu.SyncGrid or finish: one grid phase (#664)
                writer.AppendLine($"while ({AnyGridActive})");
                using (writer.Scope())
                {
                    WriteManagedGridPhase(writer, kernel, sharing);
                }
            }
            else
            {
                // [WHY] A block runs until every thread has finished, so one pass is the whole launch; a second one would
                // run the blocks again, as their contexts are new
                WriteManagedBlockLoop(writer, kernel, sharing);
            }
        }

        // A failure of the launch itself after a thread failed (a stall, a block that finished at a grid sync) does not
        // replace the first failure
        writer.AppendLine($"catch (global::System.Exception) when ({FirstFailure} is not null)");
        using (writer.Scope())
        {
            writer.AppendLine($"{FirstFailure}.Throw();");
        }

        writer.AppendLine("finally");
        using (writer.Scope())
        {
            writer.AppendLine($"{ManagedNames.Context}.EndGrid();");
        }

        writer.AppendLine($"{FirstFailure}?.Throw();");
    }

    // One grid phase of a cooperative kernel: every block in turn, then the check that no block finished while others
    // wait
    private static void WriteManagedGridPhase(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan sharing)
    {
        writer.AppendLine($"{AnyGridActive} = false;");
        writer.AppendLine($"int {FirstFinishedBlock} = -1;");
        writer.AppendLine($"bool {AnyBlockAtGridSync} = false;");
        WriteManagedBlockLoop(writer, kernel, sharing);

        // After a thread failed, the launch ends at the grid sync
        writer.AppendLine($"if ({FirstFailure} is not null)");
        using (writer.Scope())
        {
            writer.AppendLine("break;");
        }

        // A block that finished while others wait never arrives at the grid sync of the GPU
        writer.AppendLine($"if ({AnyBlockAtGridSync} && {FirstFinishedBlock} >= 0)");
        using (writer.Scope())
        {
            var messageName = SymbolDisplay.FormatLiteral(kernel.MessageName, quote: true);
            writer.Append($"throw {ManagedNames.Context}.BlockFinishedAtGridSync(");
            writer.AppendLine($"{messageName}, {FirstFinishedBlock}, gridDimX, gridDimY);");
        }
    }

    // for (<int or long> __curius_block_index = 0; ...) { <one block> }
    private static void WriteManagedBlockLoop(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan sharing)
    {
        var indexType = kernel.IsCooperative ? "int" : "long";
        var blockCount = GetBlockCount(kernel);
        writer.AppendLine(
            $"for ({indexType} {BlockLoopIndex} = 0; {BlockLoopIndex} < {blockCount}; {BlockLoopIndex}++)");
        using (writer.Scope())
        {
            WriteManagedBlock(writer, kernel, sharing);
        }
    }

    // One block of the managed launcher, stepped until its threads reach Gpu.SyncGrid or finish
    private static void WriteManagedBlock(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan sharing)
    {
        if (kernel.IsCooperative)
        {
            writer.AppendLine($"int {BlockX} = {BlockLoopIndex} % (int)gridDimX;");
            writer.AppendLine($"int {BlockY} = ({BlockLoopIndex} / (int)gridDimX) % (int)gridDimY;");
            writer.AppendLine($"int {BlockZ} = {BlockLoopIndex} / (int)(gridDimX * gridDimY);");
        }
        else
        {
            LaunchLimitEmitter.WriteBlockCoordinates(writer);
            WriteManagedContextReset(writer, kernel);
        }

        writer.AppendLine($"{ManagedNames.Context}.IsActive = true;");
        writer.AppendLine("try");
        using (writer.Scope())
        {
            WriteManagedBlockSetup(writer);
            if (kernel.IsCooperative && kernel.ReachesWarpShuffle)
            {
                WriteManagedExitedLanes(writer, kernel);
            }

            if (kernel.IsCooperative)
            {
                // The threads that wait at the grid sync go on in this phase
                writer.AppendLine(
                    $"global::System.Array.Clear({ThreadAtGridSync}, {BlockLoopIndex} * {ThreadsPerBlock}, {ThreadsPerBlock});");
                writer.AppendLine($"bool {BlockAtGridSyncFlag} = false;");
            }

            WriteManagedBarrierRounds(writer, kernel, sharing);
            if (kernel.IsCooperative)
            {
                WriteManagedBlockGridSyncStatus(writer, kernel);
            }
        }

        writer.AppendLine("finally");
        using (writer.Scope())
        {
            writer.AppendLine($"{ManagedNames.Context}.IsActive = false;");
        }
    }

    // A cooperative kernel's block runs again in the next grid phase, after the warp collectives of another block: the
    // threads of the block that have exited stay out of its warp collectives
    // for (<threads of the block>) { if (<exited>) { ManagedGpuContext.MarkWarpLaneExited(<thread>); } }
    private static void WriteManagedExitedLanes(SourceWriter writer, in KernelHostModel kernel)
    {
        var contextSlot = kernel.IsUnsafeContext ? PinnedContexts : Contexts;
        writer.AppendLine($"for (int {ThreadLoopIndex} = 0; {ThreadLoopIndex} < {ThreadsPerBlock}; {ThreadLoopIndex}++)");
        using (writer.Scope())
        {
            writer.AppendLine(
                $"if ({contextSlot}[{BlockLoopIndex} * {ThreadsPerBlock} + {ThreadLoopIndex}].{CuriusInternalNames.StateMachine.State} == -1)");
            using (writer.Scope())
            {
                writer.AppendLine($"{ManagedNames.Context}.MarkWarpLaneExited({ThreadLoopIndex});");
            }
        }
    }

    // The block's coordinates and dimensions in ManagedGpuContext, and a fresh warp exchange
    private static void WriteManagedBlockSetup(SourceWriter writer)
    {
        writer.AppendLine($"{ManagedNames.Context}.{ManagedNames.BlockIdxXName} = {BlockX};");
        writer.AppendLine($"{ManagedNames.Context}.{ManagedNames.BlockIdxYName} = {BlockY};");
        writer.AppendLine($"{ManagedNames.Context}.{ManagedNames.BlockIdxZName} = {BlockZ};");
        writer.AppendLine($"{ManagedNames.Context}.BlockDimX = (int)blockDimX;");
        writer.AppendLine($"{ManagedNames.Context}.BlockDimY = (int)blockDimY;");
        writer.AppendLine($"{ManagedNames.Context}.BlockDimZ = (int)blockDimZ;");
        writer.AppendLine($"{ManagedNames.Context}.GridDimX = (int)gridDimX;");
        writer.AppendLine($"{ManagedNames.Context}.GridDimY = (int)gridDimY;");
        writer.AppendLine($"{ManagedNames.Context}.GridDimZ = (int)gridDimZ;");
        writer.AppendLine($"{ManagedNames.Context}.ResetWarpExchange();");
        // The race detector starts a new epoch for the block, whichever grid phase it runs in
        writer.AppendLine($"{ManagedNames.Context}.{CuriusInternalNames.RaceAccess.BeginBlock}();");
    }

    // [WHY] A thread that reached a barrier waits there while the other threads of the block go on to it: they may need
    // more steps (a shuffle before it). When no thread can run, the threads at a block barrier pass it together; the
    // block's part of the phase ends when no thread can run and none waits at a block barrier.
    // bool anyBlockActive = true; while (anyBlockActive) { anyBlockActive = false; <threads> <block barrier release> }
    private static void WriteManagedBarrierRounds(SourceWriter writer, in KernelHostModel kernel,
        in ArraySharingPlan sharing)
    {
        writer.AppendLine($"bool {AnyBlockActive} = true;");
        if (kernel.ReachesWarpShuffle)
        {
            writer.AppendLine($"int {Round} = 0;");
        }

        writer.AppendLine($"while ({AnyBlockActive})");
        using (writer.Scope())
        {
            writer.AppendLine($"{AnyBlockActive} = false;");
            if (kernel.ReachesWarpShuffle)
            {
                writer.AppendLine($"{Round}++;");
                writer.AppendLine($"bool {Stepped} = false;");
            }

            writer.AppendLine($"for (int {ThreadLoopIndex} = 0; {ThreadLoopIndex} < {ThreadsPerBlock}; {ThreadLoopIndex}++)");
            using (writer.Scope())
            {
                WriteManagedThreadStep(writer, kernel, sharing);
            }

            if (kernel.ReachesWarpShuffle)
            {
                // [WHY] A thread that waits at a warp collective counts as one that can go on, so a round in which none of
                // them ran means that they wait for lanes that never reach the same call (#1468)
                writer.AppendLine($"if ({AnyBlockActive} && !{Stepped})");
                using (writer.Scope())
                {
                    writer.AppendLine($"throw {ManagedNames.Context}.WarpStall({ThreadsPerBlock});");
                }
            }

            WriteManagedBlockBarrierRelease(writer, kernel);
        }
    }

    // if (!__curius_any_block_active) { [<the check for a split block>] for (<threads of the block>) { if (<waits at the
    // block barrier>) { <release it>; __curius_any_block_active = true; } }
    //     if (__curius_any_block_active) { <the race detector's barrier>; } }
    private static void WriteManagedBlockBarrierRelease(SourceWriter writer, in KernelHostModel kernel)
    {
        writer.AppendLine($"if (!{AnyBlockActive})");
        using (writer.Scope())
        {
            if (kernel.IsCooperative)
            {
                WriteManagedSplitBlockCheck(writer, kernel);
            }

            writer.AppendLine(kernel.IsCooperative
                ? $"for (int {LinearThreadIndex} = {BlockLoopIndex} * {ThreadsPerBlock}; " +
                  $"{LinearThreadIndex} < ({BlockLoopIndex} + 1) * {ThreadsPerBlock}; {LinearThreadIndex}++)"
                : $"for (int {ThreadLoopIndex} = 0; {ThreadLoopIndex} < {ThreadsPerBlock}; {ThreadLoopIndex}++)");
            using (writer.Scope())
            {
                var slot = GetSlotIndex(kernel);
                writer.AppendLine($"if ({ThreadAtBlockBarrier}[{slot}])");
                using (writer.Scope())
                {
                    writer.AppendLine($"{ThreadAtBlockBarrier}[{slot}] = false;");
                    writer.AppendLine($"{AnyBlockActive} = true;");
                }
            }

            // The flag is set only by a thread that was released: a round that releases nobody is no barrier
            writer.AppendLine($"if ({AnyBlockActive})");
            using (writer.Scope())
            {
                writer.AppendLine($"{ManagedNames.Context}.{CuriusInternalNames.RaceAccess.Barrier}();");
            }
        }
    }

    // [WHY] A block barrier that some threads of the block wait at while others wait at the grid sync is undefined on the
    // GPU (the grid barrier waits at __syncthreads inside, which the barrier would pair with), so it is an error before
    // the barrier is released (#2421). The places are those of the Gpu.SyncThreads and Gpu.SyncGrid calls that the
    // kernel reaches: a thread does not record which of them it waits at.
    // ManagedGpuContext.ThrowIfBlockBarrierWhileGridSync(<waits>, <block>, <kernel>, <block coordinates>, <places>);
    private static void WriteManagedSplitBlockCheck(SourceWriter writer, in KernelHostModel kernel)
    {
        writer.Append($"{ManagedNames.Context}.ThrowIfBlockBarrierWhileGridSync({ThreadAtBlockBarrier}, {ThreadAtGridSync}, ");
        writer.Append($"{BlockLoopIndex} * {ThreadsPerBlock}, {ThreadsPerBlock}, ");
        writer.Append($"{Literal(kernel.MessageName)}, {BlockX}, {BlockY}, {BlockZ}, blockDimX, blockDimY, ");
        writer.AppendLine($"{Literal(kernel.BlockBarrierPlaces)}, {Literal(kernel.GridSyncPlaces)});");
    }

    // Cooperative: whether the block waits at the grid sync, with the check of its thread 0, or finished
    private static void WriteManagedBlockGridSyncStatus(SourceWriter writer, in KernelHostModel kernel)
    {
        writer.AppendLine($"if ({BlockAtGridSyncFlag})");
        using (writer.Scope())
        {
            // The grid sync of the GPU waits for thread 0 of every block. After a thread failed, the launch ends at the
            // grid sync instead (the other blocks still run to it)
            var contextSlot = kernel.IsUnsafeContext ? PinnedContexts : Contexts;
            var representative = $"{contextSlot}[{BlockLoopIndex} * {ThreadsPerBlock}]";
            writer.AppendLine(
                $"if ({FirstFailure} is null && {representative}.{CuriusInternalNames.StateMachine.State} == -1)");
            using (writer.Scope())
            {
                var messageName = SymbolDisplay.FormatLiteral(kernel.MessageName, quote: true);
                writer.Append($"throw {ManagedNames.Context}.RepresentativeFinishedAtGridSync(");
                writer.AppendLine($"{messageName}, {BlockX}, {BlockY}, {BlockZ});");
            }

            writer.AppendLine($"{AnyBlockAtGridSync} = true;");
        }

        writer.AppendLine($"else if ({FirstFinishedBlock} < 0)");
        using (writer.Scope())
        {
            writer.AppendLine($"{FirstFinishedBlock} = {BlockLoopIndex};");
        }
    }

    // One step of one thread: from where it stopped to its next barrier, grid sync or end
    private static void WriteManagedThreadStep(SourceWriter writer, in KernelHostModel kernel,
        in ArraySharingPlan sharing)
    {
        writer.AppendLine($"int {ThreadX} = {ThreadLoopIndex} % (int)blockDimX;");
        writer.AppendLine($"int {ThreadY} = ({ThreadLoopIndex} / (int)blockDimX) % (int)blockDimY;");
        writer.AppendLine($"int {ThreadZ} = {ThreadLoopIndex} / (int)(blockDimX * blockDimY);");
        writer.AppendLine($"{ManagedNames.Context}.{ManagedNames.ThreadIdxXName} = {ThreadX};");
        writer.AppendLine($"{ManagedNames.Context}.{ManagedNames.ThreadIdxYName} = {ThreadY};");
        writer.AppendLine($"{ManagedNames.Context}.{ManagedNames.ThreadIdxZName} = {ThreadZ};");

        writer.AppendLineIf(kernel.IsCooperative,
            $"int {LinearThreadIndex} = {BlockLoopIndex} * {ThreadsPerBlock} + {ThreadLoopIndex};");
        // A thread that waits at a block barrier or at the grid sync does not run
        var runnable = GetRunnableCondition(kernel);
        writer.AppendLine($"if ({runnable})");
        using (writer.Scope())
        {
            writer.AppendLineIf(kernel.IsCooperative, $"{AnyGridActive} = true;");
            // A thread that waits at a warp collective runs once the lanes of its mask have met there (#1468)
            if (kernel.ReachesWarpShuffle)
            {
                writer.AppendLine($"if ({ManagedNames.Context}.WarpCanRun({ThreadLoopIndex}, {Round}))");
            }

            using (kernel.ReachesWarpShuffle ? writer.Scope() : default)
            {
                writer.AppendLineIf(kernel.ReachesWarpShuffle, $"{Stepped} = true;");
                writer.AppendLine("try");
                using (writer.Scope())
                {
                    // The state machines of the kernel and of the device functions it calls request a grid sync (#665)
                    // and report a block barrier through thread-static flags; the launcher steps one GPU thread at a
                    // time on this host thread
                    writer.AppendLine($"{ManagedNames.Context}.{ManagedNames.GridSyncRequestedName} = false;");
                    writer.AppendLine($"{ManagedNames.Context}.{ManagedNames.BlockBarrierRequestedName} = false;");
                    WriteStateMachineCall(writer, kernel, sharing);
                    WriteManagedWaits(writer, kernel);
                }

                WriteManagedThreadFailureCatch(writer, kernel);
                if (kernel.ReachesWarpShuffle)
                {
                    WriteManagedExitCheck(writer, kernel);
                }
            }

            // The next round runs while a thread can go on: one that stopped at a shuffle runs again, one at a barrier
            // waits
            writer.AppendLine($"if ({runnable})");
            using (writer.Scope())
            {
                writer.AppendLine($"{AnyBlockActive} = true;");
            }
        }
    }

    // The exception ends the step of the thread, which has finished and waits nowhere; the first one is thrown at the
    // end of the launch. An exception that left a generic struct constructor left its type-key salt set, which the next
    // thread would use for its shared memory sites.
    // catch (Exception __curius_failure) { __curius_first_failure ??= ExceptionDispatchInfo.Capture(__curius_failure);
    // ManagedGpuContext.ResetTypeKeyScope(); <context>.__curius_state = -1; <its waits> = false; }
    private static void WriteManagedThreadFailureCatch(SourceWriter writer, in KernelHostModel kernel)
    {
        writer.AppendLine($"catch (global::System.Exception {Failure})");
        using (writer.Scope())
        {
            writer.AppendLine($"{FirstFailure} ??= {ExceptionDispatchInfo}.Capture({Failure});");
            writer.AppendLine($"{ManagedNames.Context}.ResetTypeKeyScope();");
            writer.AppendLine($"{GetContextSlot(kernel)}.{CuriusInternalNames.StateMachine.State} = -1;");
            writer.AppendLine($"{ThreadAtBlockBarrier}[{GetSlotIndex(kernel)}] = false;");
            if (kernel.IsCooperative)
            {
                writer.AppendLine($"{ThreadAtGridSync}[{LinearThreadIndex}] = false;");
            }
        }
    }

    // <context>.__curius_state != -1 && !__curius_thread_at_block_barrier[<thread>]
    private const string RunnableCondition =
        $"{BlockContext}.{CuriusInternalNames.StateMachine.State} != -1 && " +
        $"!{ThreadAtBlockBarrier}[{ThreadLoopIndex}]";

    // The same through the pinned pointer (unsafe contexts)
    private const string PinnedRunnableCondition =
        $"{PinnedBlockContext}.{CuriusInternalNames.StateMachine.State} != -1 && " +
        $"!{ThreadAtBlockBarrier}[{ThreadLoopIndex}]";

    // <context>.__curius_state != -1 && !__curius_thread_at_block_barrier[<thread>] &&
    // !__curius_thread_at_grid_sync[<thread>]
    private const string CooperativeRunnableCondition =
        $"{GridContext}.{CuriusInternalNames.StateMachine.State} != -1 && " +
        $"!{ThreadAtBlockBarrier}[{LinearThreadIndex}] && !{ThreadAtGridSync}[{LinearThreadIndex}]";

    private const string PinnedCooperativeRunnableCondition =
        $"{PinnedGridContext}.{CuriusInternalNames.StateMachine.State} != -1 && " +
        $"!{ThreadAtBlockBarrier}[{LinearThreadIndex}] && !{ThreadAtGridSync}[{LinearThreadIndex}]";

    // Whether the thread being stepped can run: it has not finished and does not wait
    private static string GetRunnableCondition(in KernelHostModel kernel) =>
        (kernel.IsCooperative, kernel.IsUnsafeContext) switch
        {
            (true, true) => PinnedCooperativeRunnableCondition,
            (true, false) => CooperativeRunnableCondition,
            (false, true) => PinnedRunnableCondition,
            (false, false) => RunnableCondition
        };

    // A thread that has exited no longer takes part in a warp collective
    // if (<context>.__curius_state == -1) { ManagedGpuContext.MarkWarpLaneExited(<thread>); }
    private static void WriteManagedExitCheck(SourceWriter writer, in KernelHostModel kernel)
    {
        writer.AppendLine($"if ({GetContextSlot(kernel)}.{CuriusInternalNames.StateMachine.State} == -1)");
        using (writer.Scope())
        {
            writer.AppendLine($"{ManagedNames.Context}.MarkWarpLaneExited({ThreadLoopIndex});");
        }
    }

    // <state machine>(<arguments>, __curius_contexts[<thread>][, ref __curius_auto_result[<thread of the grid>]]);
    private static void WriteStateMachineCall(SourceWriter writer, in KernelHostModel kernel,
        in ArraySharingPlan sharing)
    {
        writer.Append($"{kernel.StateMachineName}(");
        foreach (var p in kernel.Parameters)
        {
            // An in parameter that may alias an all-[In] group uses its rebound ref readonly local (#2400)
            writer.Append(p.RefKind switch
            {
                RefKind.Ref or RefKind.Out => "ref ",
                RefKind.RefReadOnlyParameter => "in ",
                _ when p.IsInReference => "in ",
                _ => string.Empty
            });
            writer.Append(sharing.ManagedArgumentName(p.Ordinal));
            writer.Append(", ");
        }

        writer.AppendIf(kernel.IsUnsafeContext, "&");
        writer.Append(GetContextSlot(kernel));
        if (kernel.ReturnsValue)
        {
            // The results are those of the grid, whose index is a long where the block index is
            writer.Append($", ref {CuriusInternalNames.ReturnValue.Buffer}");
            writer.Append(kernel.IsCooperative
                ? $"[{LinearThreadIndex}]"
                : $"[{BlockLoopIndex} * {ThreadsPerBlock} + {ThreadLoopIndex}]");
        }

        writer.AppendLine(");");
    }

    // After a step: a thread that reached the grid sync (cooperative: waits; otherwise an error) or a block barrier waits
    private static void WriteManagedWaits(SourceWriter writer, in KernelHostModel kernel)
    {
        writer.AppendLine($"if ({ManagedNames.Context}.{ManagedNames.GridSyncRequestedName})");
        using (writer.Scope())
        {
            if (kernel.IsCooperative)
            {
                writer.AppendLine($"{ThreadAtGridSync}[{LinearThreadIndex}] = true;");
                writer.AppendLine($"{BlockAtGridSyncFlag} = true;");
            }
            else
            {
                // Undefined on the GPU: grid.sync() in a launch that is not cooperative
                var messageName = SymbolDisplay.FormatLiteral(kernel.MessageName, quote: true);
                writer.Append($"throw {ManagedNames.Context}.GridSyncInKernelThatIsNotCooperative(");
                writer.AppendLine($"{messageName});");
            }
        }

        writer.AppendLine($"if ({ManagedNames.Context}.{ManagedNames.BlockBarrierRequestedName})");
        using (writer.Scope())
        {
            writer.AppendLine($"{ThreadAtBlockBarrier}[{GetSlotIndex(kernel)}] = true;");
        }
    }
}
