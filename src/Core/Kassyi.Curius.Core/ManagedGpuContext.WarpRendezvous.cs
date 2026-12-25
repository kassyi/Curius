using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Core;

// The lanes of a warp meet at a warp collective (#1468) by the rule CUDA gives: each lane publishes its value and waits;
// the launcher runs it again when every lane of the mask that has not exited (in an earlier round) waits at the same call
// of the same frame with the same mask since an earlier round, and reports lanes that never meet. How often a lane reached
// the call does not matter (#2131), nor in which pass of the loops around it. The pass (the iteration key, which the call
// path adds up) only keeps the check of the lanes that have exited to one pass (CheckExitedLanes). The native CPU prelude (WarpAndHints.hpp)
// implements the same.
public static partial class ManagedGpuContext
{
    // The pass numbers of the loops around a call, outermost first, along the whole call path (the iteration key)
    [InlineArray(WarpKeyCapacity)]
    internal struct WarpKeyBuffer
    {
        private ulong _first;
    }

    internal struct WarpRecord
    {
        public ulong Value;
        public uint Path;
        public int Site;
        public int KeyDepth;
        public bool Used;
        public int Round;

        // The round in which its thread went on and read the call, 0 while it waits
        public int ReadRound;
        public uint Mask;

        // The decision of a round for the lanes that wait at one call with one mask (DecideWarpLanes): the round it
        // holds for (0 for none), the lanes it found and the ones it misses
        public int DecidedRound;
        public uint Lanes;
        public uint Missing;
        public string? Name;
        public string? Location;
    }

    // The call a lane reads: the frame and the call in its body
    internal readonly record struct WarpInstance(uint Path, int Site);

    internal readonly record struct WarpRegion(uint Path, int Site);

    private const int WarpRecordSlots = 2;

    // The branches a thread can be inside at once (the native kernel context keeps as many)
    private const int WarpRegionCapacity = 16;

    // The loops around a call, along the whole call path, that the iteration key can name (the native kernel context
    // keeps as many); the passes of a call inside more are not known (WarpUnknownDepth)
    private const int WarpKeyCapacity = 16;

    // The name with which Warp.ActiveMask() publishes (WarpShuffleShape in the compiler)
    private const string ActiveMaskName = "Warp.ActiveMask";

    // The number of keys of a call whose passes are not known
    private const int WarpUnknownDepth = WarpKeyCapacity + 1;

    private static WarpRecord[] WarpRecords =>
        BlockState.WarpRecords ??= new WarpRecord[WarpRecordSlots * MaxThreadsPerBlock];

    private static int[] WarpRecordNext => BlockState.WarpRecordNext ??= new int[MaxThreadsPerBlock];

    // The keys of the loops around the calls of the callers of the running frame of each thread: WarpKeyCapacity per thread
    private static ulong[] WarpKeys => BlockState.WarpKeys ??= new ulong[WarpKeyCapacity * MaxThreadsPerBlock];

    // The number of keys a thread's next callee frame starts after (set at the call, read by the callee as it starts)
    private static int[] WarpCallBase => BlockState.WarpCallBase ??= new int[MaxThreadsPerBlock];

    private static bool[] WarpWaiting => BlockState.WarpWaiting ??= new bool[MaxThreadsPerBlock];

    private static bool[] WarpExited => BlockState.WarpExited ??= new bool[MaxThreadsPerBlock];

    private static int[] WarpExitRound => BlockState.WarpExitRound ??= new int[MaxThreadsPerBlock];

    private static ManagedWarpCalls WarpCalls => BlockState.WarpCalls ??= new ManagedWarpCalls();

    // [WHY] An exit is visible from the round after it, as every other arrival is (a publish, a lane that reached the end
    // of a branch): the lanes run one after another in a round, so a lane that exited earlier in the round than the
    // lane that asks would otherwise count as gone and a later one as still there, and the value of Warp.ActiveMask()
    // would depend on the order of the threads. The native prelude does the same
    private static bool HasWarpExitedBefore(int tid, int round) => WarpExited[tid] && WarpExitRound[tid] < round;

    /// <summary>
    /// Forgets the warp collectives of the threads at the start of a block. The launcher then marks the threads of the
    /// block that have exited (<see cref="MarkWarpLaneExited"/>).
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void ResetWarpExchange() => ResetWarpExchange(LinearBlockId);

    // The same for the block with that linear index, whatever block the coordinates of the calling thread name
    internal static void ResetWarpExchange(long block)
    {
        var state = BlockState;
        BeginWarpCalls(state, block);
        Array.Clear(WarpRecords);
        Array.Clear(WarpRecordNext);
        Array.Clear(WarpCallBase);
        Array.Clear(WarpWaiting);
        Array.Clear(WarpExited);
        Array.Clear(WarpExitRound);
        state.WarpRound = 0;
        if (state.WarpRegionDepth != null)
        {
            Array.Clear(state.WarpRegionDepth);
            Array.Clear(WarpReconverging);
            Array.Clear(WarpDecidedRound);
        }
    }

    // [WHY] How the threads called each collective is kept over the grid phases of a cooperative kernel, unlike the values
    // they published: the frames of the native kernel context keep them too, and an exited lane of an earlier phase is
    // compared with the lanes that go on. Every other block
    // starts without any
    private static void BeginWarpCalls(ManagedBlockState state, long block)
    {
        if (state.PerBlockWarpCalls is not { } blocks)
        {
            WarpCalls.Clear(BlockDimX * BlockDimY * BlockDimZ);
        }
        else if (blocks.TryGetValue(block, out var calls))
        {
            state.WarpCalls = calls;
        }
        else
        {
            state.WarpCalls = new ManagedWarpCalls();
            state.WarpCalls.Clear(BlockDimX * BlockDimY * BlockDimZ);
            blocks.Add(block, state.WarpCalls);
        }
    }

    /// <summary>
    /// Records that a thread of the block has exited in the current round: it no longer takes part in a warp collective
    /// from the next round on. A thread marked before the first round (a cooperative kernel's earlier grid phase) is out
    /// from the start.
    /// For generated code only.
    /// </summary>
    /// <param name="threadIndex">The linear index of the thread in its block.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void MarkWarpLaneExited(int threadIndex)
    {
        if (WarpExited[threadIndex])
        {
            return;
        }

        WarpExited[threadIndex] = true;
        WarpExitRound[threadIndex] = BlockState.WarpRound;
    }

    /// <summary>
    /// Whether a thread of the block takes its next step in this round: it does not wait at a warp collective, or every
    /// lane of the mask that has not exited in an earlier round published the same instance in an earlier round. The
    /// lanes of a group all go on in the same round, so none of them publishes twice before the others have read.
    /// For generated code only.
    /// </summary>
    /// <param name="threadIndex">The linear index of the thread in its block.</param>
    /// <param name="round">The launcher's round of the block, counted from 1.</param>
    /// <returns>Whether the thread runs in this round.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static bool WarpCanRun(int threadIndex, int round)
    {
        var state = BlockState;
        state.WarpRound = round;
        if (state.WarpReconverging != null)
        {
            // A lane that waits where a branch ends goes on once the lanes that entered it with it have arrived (#844)
            DecideReconvergence(threadIndex, round);
            if (state.WarpReconverging[threadIndex])
            {
                return WarpMayPass[threadIndex];
            }
        }

        return !WarpWaiting[threadIndex] || DecideWarpLanes(threadIndex, round) == 0u;
    }

    /// <summary>
    /// The error of a round in which no thread of the block could run while some wait at a warp collective: a lane of
    /// their mask that has not exited never reaches the same call with them, which CUDA leaves undefined.
    /// For generated code only.
    /// </summary>
    /// <param name="threadsPerBlock">The threads of the block.</param>
    /// <returns>The exception to throw, which names the first such lane.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static InvalidOperationException WarpStall(int threadsPerBlock)
    {
        var state = BlockState;
        for (var tid = 0; tid < threadsPerBlock; tid++)
        {
            if (WarpExited[tid] || !WarpWaiting[tid])
            {
                continue;
            }

            var missing = GetMissingLanes(tid, int.MaxValue, out _);
            if (missing == 0u)
            {
                continue;
            }

            ref readonly var wait = ref WarpRecords[GetWaitSlot(tid)];
            var first = BitOperations.TrailingZeroCount(missing);
            var other = (tid & ~31) + first;
            var isReconverging = state.WarpReconverging != null && state.WarpReconverging[other];
            if (!isReconverging && WarpWaiting[other])
            {
                ref readonly var otherWait = ref WarpRecords[GetWaitSlot(other)];
                if (otherWait.Path == wait.Path && otherWait.Site == wait.Site && otherWait.Mask != wait.Mask)
                {
                    return MaskMismatch(wait.Name ?? "", wait.Location ?? "", wait.Mask, tid & 31, otherWait.Mask, first,
                        tid / 32);
                }
            }

            var where = isReconverging
                ? $"waits for the other lanes where the branch or call at {WarpReconvergeLocation[other]} ends"
                : WarpWaiting[other]
                    ? $"waits at {WarpRecords[GetWaitSlot(other)].Name} at {WarpRecords[GetWaitSlot(other)].Location}"
                    : "waits at a barrier or has not reached it";
            return new InvalidOperationException(
                $"Curius: {wait.Name} at {wait.Location} in lane {tid & 31} of warp {tid / 32} " +
                $"waits for lanes 0x{missing:X8} of its mask 0x{wait.Mask:X8}, " +
                $"which never reach the same call: lane {first} {where} " +
                "(CUDA leaves the result undefined unless every lane of the mask that has not exited " +
                "calls it with the same mask)");
        }

        return new InvalidOperationException(
            "Curius: the threads of a block wait for each other at warp collectives that never complete");
    }

    /// <summary>Internal: publishes the value of the calling lane at a warp collective. Do not use directly.</summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="root">Unused: the managed path keeps the published values itself.</param>
    /// <param name="frame">The frame the call is in.</param>
    /// <param name="site">The number of the call in the body of its function.</param>
    /// <param name="mask">The lanes that take part.</param>
    /// <param name="value">The value of the lane (0 for <c>Gpu.SyncWarp</c>).</param>
    /// <param name="name">The C# name of the call, for the error messages.</param>
    /// <param name="location">The place of the call in the C# source, for the error messages.</param>
    /// <param name="keyBase">The number of keys of the loops around the calls that led to the frame.</param>
    /// <param name="keys">The pass numbers of the loops around the call in the frame, outermost first.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __curius_warp_publish<TFrame, T>(int root, ref TFrame frame, int site, uint mask, T value,
        string name, string location, uint keyBase, params ReadOnlySpan<ulong> keys)
        where TFrame : IManagedWarpFrame where T : unmanaged
    {
        var tid = LinearThreadId;
        var depth = WriteWarpKeys(tid, keyBase, keys);
        PublishWarp(tid, ref frame, site, mask, value, name, location, depth);
    }

    // The publication of a lane: its record names the instance by the frame, the site and the first depth keys of the
    // thread (WarpKeys), which the callers and the call wrote before. WarpCalls keeps a copy of them for the lanes that
    // read the call after this one has exited
    private static void PublishWarp<TFrame, T>(int tid, ref TFrame frame, int site, uint mask, T value, string name,
        string location, int depth) where TFrame : IManagedWarpFrame where T : unmanaged
    {
        var slot = WarpRecordSlots * tid + WarpRecordNext[tid];
        WarpRecordNext[tid] ^= 1;
        ulong raw = 0;
        Unsafe.WriteUnaligned(ref Unsafe.As<ulong, byte>(ref raw), value);
        WarpRecords[slot] = new WarpRecord
        {
            Value = raw,
            Path = frame.WarpPath,
            Site = site,
            KeyDepth = depth,
            Used = true,
            Round = BlockState.WarpRound,
            Mask = mask,
            Name = name,
            Location = location
        };
        // [WHY] Warp.ActiveMask() has no mask to check (CheckExitedLanes), so its calls are not kept. The mask 0 does not tell it
        // apart: a shuffle may pass it too, and reads no lane when its source is outside the width
        if (name != ActiveMaskName)
        {
            WarpCalls.Record(tid, new WarpInstance(frame.WarpPath, site), mask, depth,
                WarpKeys.AsSpan(WarpKeyCapacity * tid, Math.Min(depth, WarpKeyCapacity)));
        }

        WarpWaiting[tid] = true;
        RaceWarpArrive(tid, slot);
    }

    /// <summary>
    /// Internal: the calling lane calls a device function that reaches a warp collective: its keys are the keys of its
    /// callers, then the keys of the loops around the call, which the callee starts from. Do not use directly.
    /// </summary>
    /// <param name="root">Unused.</param>
    /// <param name="keyBase">The number of keys of the loops around the calls that led to the frame that calls.</param>
    /// <param name="keys">The pass numbers of the loops around the call, outermost first.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void __curius_warp_call_keys(int root, uint keyBase, params ReadOnlySpan<ulong> keys)
    {
        var tid = LinearThreadId;
        WarpCallBase[tid] = WriteWarpKeys(tid, keyBase, keys);
    }

    /// <summary>
    /// Internal: the number of keys of the loops around the calls that led to the device function that starts, which its
    /// caller left (<see cref="__curius_warp_call_keys"/>). Do not use directly.
    /// </summary>
    /// <param name="root">Unused.</param>
    /// <returns>The number of keys of its callers.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static uint __curius_warp_call_base(int root) => (uint)WarpCallBase[LinearThreadId];

    // Writes the keys of the loops around a call after the keys of its callers, and returns the number of keys of the call.
    // More loops than the keys can name give WarpUnknownDepth: the lanes meet there as at any other call, and only the
    // check of the lanes that have exited leaves it out
    private static int WriteWarpKeys(int tid, uint keyBase, ReadOnlySpan<ulong> keys)
    {
        if (keyBase + (long)keys.Length > WarpKeyCapacity)
        {
            return WarpUnknownDepth;
        }

        keys.CopyTo(WarpKeys.AsSpan(WarpKeyCapacity * tid + (int)keyBase, keys.Length));
        return (int)keyBase + keys.Length;
    }

    /// <summary>Internal mock for <c>Gpu.SyncWarp</c>: the lanes of the mask meet. Do not use directly.</summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <param name="root">Unused: the managed path keeps the published values itself.</param>
    /// <param name="frame">The frame the call is in.</param>
    /// <param name="site">The number of the call in the body of its function.</param>
    /// <param name="mask">The lanes that take part.</param>
    /// <param name="location">The place of the call in the C# source, for the error message.</param>
    /// <exception cref="InvalidOperationException">
    /// The mask does not contain the caller's lane, or the lanes pass different masks.
    /// </exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __curius_warp_sync_read<TFrame>(int root, ref TFrame frame, int site, uint mask, string location)
        where TFrame : IManagedWarpFrame
    {
        var tid = LinearThreadId;
        var instance = BeginWarpRead(ref frame, site);
        var lanes = GetVoteLanes(tid, instance, mask, "Gpu.SyncWarp", location);
        // Only Gpu.SyncWarp orders memory between the lanes: a shuffle, a vote or a reduction does not (CUDA gives them no
        // memory ordering)
        RaceWarpJoin(tid, instance, lanes);
    }

    /// <summary>
    /// Internal: <c>Warp.ActiveMask()</c> (#844): the lanes of the caller's warp that stopped at the same call in the
    /// same round, which the lanes that reach it together on the GPU do. Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <param name="root">Unused: the managed path keeps the published values itself.</param>
    /// <param name="frame">The frame the call is in.</param>
    /// <param name="site">The number of the call in the body of its function.</param>
    /// <param name="location">The place of the call in the C# source, for the error message.</param>
    /// <returns>
    /// The lanes that took the same way through the thread-dependent branches since they last ran together and have not
    /// exited (a lane that has exited since it stopped at the call still counts).
    /// </returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static uint __curius_warp_active_mask_read<TFrame>(int root, ref TFrame frame, int site, string location)
        where TFrame : IManagedWarpFrame
    {
        var tid = LinearThreadId;
        var instance = BeginWarpRead(ref frame, site);
        var round = WarpRecords[GetWaitSlot(tid)].Round;
        var threads = BlockDimX * BlockDimY * BlockDimZ;
        var warpBase = tid & ~31;
        var lanes = 0u;
        for (var lane = 0; lane < 32 && warpBase + lane < threads; lane++)
        {
            for (var i = 0; i < WarpRecordSlots; i++)
            {
                ref readonly var record = ref WarpRecords[WarpRecordSlots * (warpBase + lane) + i];
                if (record.Used && record.Round == round && record.Site == instance.Site &&
                    record.Path == instance.Path)
                {
                    lanes |= 1u << lane;
                    break;
                }
            }
        }

        return lanes;
    }

    /// <summary>
    /// Internal: the calling lane enters a thread-dependent branch or loop of a method that reaches
    /// <c>Warp.ActiveMask()</c> (#844). Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <param name="root">Unused.</param>
    /// <param name="frame">The frame the branch is in.</param>
    /// <param name="site">The number of the branch in the body of its function.</param>
    /// <exception cref="InvalidOperationException">The lane is inside too many branches at once.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __curius_warp_region_enter<TFrame>(int root, ref TFrame frame, int site)
        where TFrame : IManagedWarpFrame
    {
        var tid = LinearThreadId;
        var depth = WarpRegionDepth[tid];
        if (depth == WarpRegionCapacity)
        {
            throw new InvalidOperationException(
                $"Curius: a thread is inside more than {WarpRegionCapacity} thread-dependent branches and loops at once " +
                "in methods that reach Warp.ActiveMask(); the CPU paths cannot follow which lanes run together");
        }

        WarpRegions[WarpRegionCapacity * tid + depth] = new WarpRegion(frame.WarpPath, site);
        WarpRegionDepth[tid] = depth + 1;
    }

    /// <summary>Internal: the calling lane leaves a branch by a jump out of it (#844). Do not use directly.</summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <param name="root">Unused.</param>
    /// <param name="frame">The frame the branch is in.</param>
    /// <param name="site">The number of the branch in the body of its function.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __curius_warp_region_leave<TFrame>(int root, ref TFrame frame, int site)
        where TFrame : IManagedWarpFrame
    {
        var tid = LinearThreadId;
        var depth = WarpRegionDepth[tid];
        var top = depth > 0 ? WarpRegions[WarpRegionCapacity * tid + depth - 1] : default;
        if (depth == 0 || top.Site != site || top.Path != frame.WarpPath)
        {
            throw new InvalidOperationException(
                "Curius: internal error: a thread left a branch it is not inside (please report this Curius bug)");
        }

        WarpRegionDepth[tid] = depth - 1;
    }

    /// <summary>
    /// Internal: the calling lane arrives where the innermost branch it is inside ends and waits for the other lanes
    /// that entered it (#844). Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <param name="root">Unused.</param>
    /// <param name="frame">The frame the branch is in.</param>
    /// <param name="site">The number of the branch in the body of its function.</param>
    /// <param name="location">The place of the branch in the C# source, for the error message of a stall.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __curius_warp_reconverge_arrive<TFrame>(int root, ref TFrame frame, int site, string location)
        where TFrame : IManagedWarpFrame
    {
        var tid = LinearThreadId;
        WarpReconverging[tid] = true;
        WarpMayPass[tid] = false;
        WarpReconvergeRound[tid] = BlockState.WarpRound;
        WarpReconvergeLocation[tid] = location;
    }

    /// <summary>
    /// Internal: the lanes that entered the branch with the calling lane have arrived or left; it leaves the branch
    /// (#844). Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <param name="root">Unused.</param>
    /// <param name="frame">The frame the branch is in.</param>
    /// <param name="site">The number of the branch in the body of its function.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __curius_warp_reconverge_pass<TFrame>(int root, ref TFrame frame, int site)
        where TFrame : IManagedWarpFrame
    {
        WarpReconverging[LinearThreadId] = false;
        __curius_warp_region_leave(root, ref frame, site);
    }

    private static WarpRegion[] WarpRegions =>
        BlockState.WarpRegions ??= new WarpRegion[WarpRegionCapacity * MaxThreadsPerBlock];

    private static int[] WarpRegionDepth => BlockState.WarpRegionDepth ??= new int[MaxThreadsPerBlock];

    private static bool[] WarpReconverging => BlockState.WarpReconverging ??= new bool[MaxThreadsPerBlock];

    private static int[] WarpReconvergeRound => BlockState.WarpReconvergeRound ??= new int[MaxThreadsPerBlock];

    private static string?[] WarpReconvergeLocation =>
        BlockState.WarpReconvergeLocation ??= new string?[MaxThreadsPerBlock];

    private static int[] WarpDecidedRound => BlockState.WarpDecidedRound ??= new int[MaxThreadsPerBlock / 32];

    private static bool[] WarpMayPass => BlockState.WarpMayPass ??= new bool[MaxThreadsPerBlock];

    // [WHY] Which waiting lanes of a warp go on is decided once per round, before any lane of the warp takes its step
    // (the first call for the warp in the round): a lane that leaves the branch by a jump earlier in the same round
    // must still hold back the lanes after it, so that every lane of the entry goes on in the same round (the native
    // prelude does the same)
    private static void DecideReconvergence(int threadIndex, int round)
    {
        var warp = threadIndex >> 5;
        if (WarpDecidedRound[warp] == round)
        {
            return;
        }

        WarpDecidedRound[warp] = round;
        var threads = BlockDimX * BlockDimY * BlockDimZ;
        var reconverging = WarpReconverging;
        for (var laneTid = warp * 32; laneTid < warp * 32 + 32 && laneTid < threads; laneTid++)
        {
            if (!WarpExited[laneTid] && reconverging[laneTid])
            {
                WarpMayPass[laneTid] = GetMissingReconvergeLanes(laneTid, round) == 0u;
            }
        }
    }

    // The other lanes of the warp of tid that have not exited and are inside the entry of the branch where tid waits,
    // and have not arrived at its end before round. A lane that arrived in this round still counts: the lanes of an
    // entry all go on in the same round (the native prelude computes the same)
    private static uint GetMissingReconvergeLanes(int tid, int round)
    {
        var region = WarpRegions[WarpRegionCapacity * tid + WarpRegionDepth[tid] - 1];
        var threads = BlockDimX * BlockDimY * BlockDimZ;
        var warpBase = tid & ~31;
        var missing = 0u;
        for (var lane = 0; lane < 32; lane++)
        {
            var laneTid = warpBase + lane;
            if (laneTid >= threads || laneTid == tid || HasWarpExitedBefore(laneTid, round))
            {
                continue;
            }

            var depth = WarpRegionDepth[laneTid];
            for (var d = 0; d < depth; d++)
            {
                if (WarpRegions[WarpRegionCapacity * laneTid + d] != region)
                {
                    continue;
                }

                var arrived = WarpReconverging[laneTid] && d + 1 == depth && WarpReconvergeRound[laneTid] < round;
                if (!arrived)
                {
                    missing |= 1u << lane;
                }

                break;
            }
        }

        return missing;
    }

    // The slot of the value that thread tid waits with: the one it published last
    private static int GetWaitSlot(int tid) => WarpRecordSlots * tid + (WarpRecordNext[tid] ^ 1);

    // The lanes of the mask that tid waits with that have not exited and do not wait at the same call with the same mask
    // since before round; lanes are the ones that do
    private static uint GetMissingLanes(int tid, int round, out uint lanes)
    {
        ref readonly var wait = ref WarpRecords[GetWaitSlot(tid)];
        var instance = new WarpInstance(wait.Path, wait.Site);
        var threads = BlockDimX * BlockDimY * BlockDimZ;
        var warpBase = tid & ~31;
        var missing = 0u;
        lanes = 0u;
        for (var lane = 0; lane < 32; lane++)
        {
            var laneTid = warpBase + lane;
            if ((wait.Mask & (1u << lane)) == 0u || laneTid >= threads || HasWarpExitedBefore(laneTid, round))
            {
                continue;
            }

            var slot = FindWarpRecord(laneTid, instance, round);
            if (slot < 0 || WarpRecords[slot].Mask != wait.Mask)
            {
                missing |= 1u << lane;
            }
            else
            {
                lanes |= 1u << lane;
            }
        }

        return missing;
    }

    // Decides once per round, for all lanes that wait at one call with one mask, which lanes take part and which are
    // missing (GetMissingLanes), and returns the missing ones for tid. [WHY] The answer is the same for each of them and
    // does not change within the round: a lane that goes on is still found by the value it reads in the round
    // (FindWarpRecord), and a publication or an exit counts from the next round. Each lane keeps the decision in the record
    // it waits with, so another group of the warp does not replace it, and a new publication or a new block starts without
    // one. The native prelude does the same
    private static uint DecideWarpLanes(int tid, int round)
    {
        ref var wait = ref WarpRecords[GetWaitSlot(tid)];
        if (wait.DecidedRound == round)
        {
            return wait.Missing;
        }

        var missing = GetMissingLanes(tid, round, out var lanes);
        wait.DecidedRound = round;
        wait.Lanes = lanes;
        wait.Missing = missing;
        var instance = new WarpInstance(wait.Path, wait.Site);
        for (var rest = lanes; rest != 0u; rest &= rest - 1u)
        {
            ref var record = ref WarpRecords[
                FindWarpRecord((tid & ~31) + BitOperations.TrailingZeroCount(rest), instance, round)];
            record.DecidedRound = round;
            record.Lanes = lanes;
            record.Missing = missing;
        }

        return missing;
    }

    // The slot of the value with which thread tid takes part in the call in round, or -1. [WHY] It is the last one the thread
    // published before round, and only while the thread waits with it or went on in this same round: the lanes that meet all
    // go on in one round and one after another, so an earlier one may already have published its next value. An older
    // value was read with the lanes it met, which no other lane can join
    private static int FindWarpRecord(int tid, in WarpInstance instance, int round)
    {
        var slot = GetWaitSlot(tid);
        if (WarpRecords[slot].Round >= round)
        {
            slot ^= 1;
        }

        ref readonly var record = ref WarpRecords[slot];
        return record.Used && record.Round < round && record.Site == instance.Site && record.Path == instance.Path &&
            (record.ReadRound == 0 || record.ReadRound == round)
                ? slot
                : -1;
    }

    // The start of a read: the lane no longer waits, and the call it reads is the one it published last; one that is not the
    // call being read is a Curius bug, never another call
    private static WarpInstance BeginWarpRead<TFrame>(ref TFrame frame, int site) where TFrame : IManagedWarpFrame
    {
        var tid = LinearThreadId;
        WarpWaiting[tid] = false;
        ref var own = ref WarpRecords[GetWaitSlot(tid)];
        if (!own.Used || own.Site != site || own.Path != frame.WarpPath)
        {
            throw new InvalidOperationException(
                $"Curius: internal error: a warp collective reads call {site} of frame {frame.WarpPath} but the lane " +
                $"published call {own.Site} of frame {own.Path} last (please report this Curius bug)");
        }

        own.ReadRound = BlockState.WarpRound;
        var instance = new WarpInstance(own.Path, own.Site);
        CheckExitedLanes(tid, instance, own);
        return instance;
    }

    // Reports a lane of the mask that has exited and passed another mask in the same pass of the loops around the
    // call, which CUDA leaves undefined (every lane of the mask that has not exited must pass the same mask, and that lane
    // had not when it called). A lane whose last call was in another pass is ignored, as CUDA ignores exited lanes; an
    // earlier call of it is not kept, so another mask there is not found. Warp.ActiveMask() has the mask 0 and so no lane
    // to check.
    // [WHY] The report does not depend on the order in which the lanes run. A lane goes on only when every other lane of its
    // mask waits with it or exited in an earlier round (GetMissingLanes), so a lane that is checked here makes no more
    // calls, and one that exits in this very round took part with the same mask. The native prelude does the same.
    // [WHY] The lanes that the decision of the round found have not exited before it, so only the others of the mask are
    // looked at: none in a warp whose lanes all take part. The keys of the thread (WarpKeys) are still the ones of the call
    // it reads: it has run nothing since it published them
    private static void CheckExitedLanes(int tid, in WarpInstance instance, in WarpRecord own)
    {
        var others = own.DecidedRound == own.ReadRound ? own.Mask & ~own.Lanes : own.Mask;
        if (others == 0u || own.KeyDepth > WarpKeyCapacity)
        {
            return;
        }

        var calls = WarpCalls;
        var keys = WarpKeys.AsSpan(WarpKeyCapacity * tid, own.KeyDepth);
        var threads = BlockDimX * BlockDimY * BlockDimZ;
        var warpBase = tid & ~31;
        for (var lane = 0; lane < 32 && warpBase + lane < threads; lane++)
        {
            if ((others & (1u << lane)) == 0u || !HasWarpExitedBefore(warpBase + lane, own.ReadRound))
            {
                continue;
            }

            var call = calls.Find(warpBase + lane, instance);
            if (!call.Used || call.Mask == own.Mask || !call.IsInPass(keys))
            {
                continue;
            }

            throw MaskMismatch(own.Name ?? "", own.Location ?? "", own.Mask, tid & 31, call.Mask, lane, tid / 32);
        }
    }

    // Reads the value that lane srcLane of the caller's warp published for the same instance of the call. Reading a
    // lane that does not exist in the block, that has exited or that does not take part, or one that called it with
    // another mask, is undefined on CUDA (the native prelude writes the same text)
    private static T ReadShuffleLane<T>(int linearTid, in WarpInstance instance, uint mask, int srcLane, string name,
        string location) where T : unmanaged
    {
        var threads = BlockDimX * BlockDimY * BlockDimZ;
        var warpBase = linearTid & ~31;
        var srcTid = warpBase + srcLane;
        if (srcTid >= threads)
        {
            throw new InvalidOperationException(
                $"Curius: {name} at {location} reads lane {srcLane} of warp {warpBase / 32}, " +
                $"which does not exist in a block of {threads} threads " +
                MissingLaneHint);
        }

        var slot = FindWarpRecord(srcTid, instance, BlockState.WarpRound);
        if (slot < 0)
        {
            throw new InvalidOperationException(WarpExited[srcTid]
                ? $"Curius: {name} at {location} in lane {linearTid & 31} reads lane {srcLane} of warp {warpBase / 32}, " +
                  "which has exited (CUDA leaves the value of a lane that does not take part undefined)"
                : $"Curius: {name} at {location} in lane {linearTid & 31} reads lane {srcLane} of warp {warpBase / 32}, " +
                  $"which does not take part: it is not in the mask 0x{mask:X8} and has not reached the same call " +
                  "(CUDA leaves the value of a lane that does not take part undefined)");
        }

        ref readonly var record = ref WarpRecords[slot];
        if (record.Mask != mask)
        {
            throw MaskMismatch(name, location, mask, linearTid & 31, record.Mask, srcLane, warpBase / 32);
        }

        var raw = record.Value;
        return Unsafe.ReadUnaligned<T>(ref Unsafe.As<ulong, byte>(ref raw));
    }

    private static InvalidOperationException MaskMismatch(string name, string location, uint mask, int lane,
        uint otherMask, int otherLane, int warp) =>
        new($"Curius: {name} at {location} has mask 0x{mask:X8} in lane {lane} and mask 0x{otherMask:X8} " +
            $"in lane {otherLane} of warp {warp} " +
            "(CUDA leaves the result undefined unless the lanes call it with the same mask)");

    // The lanes that take part in a vote, reduction, match or Gpu.SyncWarp: the lanes of the mask that reached the same
    // instance of the call. A lane of the mask that has exited does not take part, as CUDA evaluates the call for the
    // lanes of the mask that have not exited. The caller must be in the mask and every lane must pass the same mask
    private static uint GetVoteLanes(int linearTid, in WarpInstance instance, uint mask, string name, string location)
    {
        var laneId = linearTid & 31;
        if ((mask & (1u << laneId)) == 0u)
        {
            throw new InvalidOperationException(
                $"Curius: {name} at {location} has mask 0x{mask:X8} without caller lane {laneId} " +
                "(CUDA leaves the result undefined)");
        }

        // The decision that let the lane go on already names them
        ref readonly var own = ref WarpRecords[GetWaitSlot(linearTid)];
        if (own.DecidedRound == BlockState.WarpRound && own.Missing == 0u && own.Mask == mask)
        {
            return own.Lanes;
        }

        var threads = BlockDimX * BlockDimY * BlockDimZ;
        var warpBase = linearTid & ~31;
        var lanes = 0u;
        for (var lane = 0; lane < 32; lane++)
        {
            if ((mask & (1u << lane)) == 0u || warpBase + lane >= threads)
            {
                continue;
            }

            var slot = FindWarpRecord(warpBase + lane, instance, BlockState.WarpRound);
            if (slot < 0)
            {
                continue;
            }

            if (WarpRecords[slot].Mask != mask)
            {
                throw MaskMismatch(name, location, mask, laneId, WarpRecords[slot].Mask, lane, warpBase / 32);
            }

            lanes |= 1u << lane;
        }

        return lanes;
    }
}
