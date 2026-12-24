using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Core;

// The shared memory of the managed execution context: the static regions of each block and the dynamic regions placed in
// the launch's sharedMemBytes (#544)
public static partial class ManagedGpuContext
{
    internal sealed class SharedRegion
    {
        public ulong SiteKey { get; set; }

        public int TypeId { get; set; }

        public int ByteLength { get; set; }

        public byte[] Bytes { get; set; } = [];

        // What the race detector was told of the region: the block run it was registered in, and where and how long
        public int RaceRun { get; set; }

        public nint RaceStart { get; set; }

        public int RaceLength { get; set; }

        public int RaceGranule { get; set; }
    }

    private const ulong DynamicRegionAlignment = 16;

    internal sealed class DynamicSharedMemory
    {
        public byte[] Bytes { get; set; } = [];

        public ulong Cursor { get; set; }

        public int RegionCount { get; set; }

        public DynamicRegion[] Regions { get; set; } = new DynamicRegion[8];
    }

    // A region is identified by the site key alone, as on CUDA and the native CPU path: the instantiations of a generic
    // device function share it
    internal struct DynamicRegion
    {
        public ulong SiteKey;
        public ulong Offset;
        public ulong Size;

        // What the race detector was told of the region: the block run it was registered in, and where and how long
        public int RaceRun;
        public nint RaceStart;
        public ulong RaceLength;
        public int RaceGranule;
    }

    // CUDA gives every template instantiation of a device function its own __shared__ array, so the element type is part
    // of the identity of a declaration. The id is assigned once per closed type, without reflection.
    private static class SharedMemoryTypeIds
    {
        private static int s_next;

        public static int Next() => Interlocked.Increment(ref s_next);
    }

    private static class SharedMemoryTypeId<T> where T : unmanaged
    {
        public static readonly int Value = SharedMemoryTypeIds.Next();
    }

    [ThreadStatic]
    private static ulong s_currentTypeKeySalt;

    internal static ulong CurrentTypeKeySalt => s_currentTypeKeySalt;

    private static ulong[] s_typeKeyedSites = [];
    private static readonly object s_typeKeyedSitesLock = new();

    /// <summary>
    /// Registers site keys of <see cref="SharedMemory{T}"/> creations written inside the members of generic structs.
    /// Disambiguates shared memory slots across distinct closed generic struct types (#543).
    /// For generated code only.
    /// </summary>
    /// <param name="sites">The site keys to register.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RegisterTypeKeyedSites(ReadOnlySpan<ulong> sites)
    {
        if (sites.IsEmpty)
        {
            return;
        }

        lock (s_typeKeyedSitesLock)
        {
            var current = s_typeKeyedSites;
            var set = new HashSet<ulong>(current);
            foreach (var site in sites)
            {
                set.Add(site);
            }

            var array = new ulong[set.Count];
            set.CopyTo(array);
            Array.Sort(array);
            Volatile.Write(ref s_typeKeyedSites, array);
        }
    }

    internal static bool IsTypeKeyedSite(ulong siteKey)
    {
        var array = Volatile.Read(ref s_typeKeyedSites);
        return array.Length > 0 && Array.BinarySearch(array, siteKey) >= 0;
    }

    // A generic struct constructor is monomorphized per closed struct type on CUDA and on the native CPU path (#543), so
    // each closed generic struct gets a distinct 64-bit salt on the managed path without reflection. A generic ref
    // struct is a key too, so the type parameter allows one.
    private static class TypeKeySalt<TKey>
        where TKey : allows ref struct
    {
        public static readonly ulong Value = unchecked((ulong)SharedMemoryTypeIds.Next() * 0x9E3779B97F4A7C15UL);
    }

    /// <summary>
    /// Enters a generic struct scope for managed shared memory site-key disambiguation (#543): a constructor or a use
    /// of a member that declares shared memory. The salt is the one of <typeparamref name="TKey"/> alone, not combined
    /// with the salt of an enclosing scope: a use inside another use (<c>a.Stored = b.Cell</c>) runs with the closed
    /// type it names, as it does outside. For generated code only.
    /// </summary>
    /// <typeparam name="TKey">The closed generic struct type being constructed or used.</typeparam>
    /// <returns>The previous type-key salt to pass to <see cref="EndTypeKeyScope{T}"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ulong BeginTypeKeyScope<TKey>()
        where TKey : allows ref struct
    {
        var previous = s_currentTypeKeySalt;
        s_currentTypeKeySalt = TypeKeySalt<TKey>.Value;
        return previous;
    }

    /// <summary>
    /// Restores the previous type-key salt after a generic struct constructor completes, or after a use of a member
    /// that declares shared memory (#543). For generated code only.
    /// </summary>
    /// <typeparam name="T">The constructed struct type.</typeparam>
    /// <param name="previousSalt">The salt returned by <see cref="BeginTypeKeyScope{TKey}"/>.</param>
    /// <param name="value">The constructed struct value.</param>
    /// <returns><paramref name="value"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static T EndTypeKeyScope<T>(ulong previousSalt, T value)
        where T : allows ref struct
    {
        s_currentTypeKeySalt = previousSalt;
        return value;
    }

    /// <summary>
    /// <see cref="EndTypeKeyScope{T}"/> for a use that returns by reference: gives the reference back (#543). For
    /// generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the variable.</typeparam>
    /// <param name="previousSalt">The salt returned by <see cref="BeginTypeKeyScope{TKey}"/>.</param>
    /// <param name="value">The variable that the use returned.</param>
    /// <returns>A reference to <paramref name="value"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ref T EndReferenceTypeKeyScope<T>(ulong previousSalt, ref T value)
        where T : allows ref struct
    {
        s_currentTypeKeySalt = previousSalt;
        return ref value;
    }

    /// <summary>
    /// <see cref="EndTypeKeyScope{T}"/> for a use that returns by read-only reference: gives the reference back (#543).
    /// For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the variable.</typeparam>
    /// <param name="previousSalt">The salt returned by <see cref="BeginTypeKeyScope{TKey}"/>.</param>
    /// <param name="value">The variable that the use returned.</param>
    /// <returns>A read-only reference to <paramref name="value"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ref readonly T EndReadOnlyReferenceTypeKeyScope<T>(ulong previousSalt, ref readonly T value)
        where T : allows ref struct
    {
        s_currentTypeKeySalt = previousSalt;
        return ref value;
    }

    /// <summary>
    /// <see cref="EndTypeKeyScope{T}"/> for a use that is a pointer or a function pointer, which C# does not take as a
    /// type argument (#543). For generated code only.
    /// </summary>
    /// <param name="previousSalt">The salt returned by <see cref="BeginTypeKeyScope{TKey}"/>.</param>
    /// <param name="value">The pointer.</param>
    /// <returns><paramref name="value"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static unsafe void* EndPointerTypeKeyScope(ulong previousSalt, void* value)
    {
        s_currentTypeKeySalt = previousSalt;
        return value;
    }

    /// <summary>
    /// The key of a <see cref="SharedMemory{T}"/> declaration in the copy of a member of a generic struct, for the closed
    /// type whose type-key scope is open: each closed type has a buffer of its own. For generated code only.
    /// </summary>
    /// <param name="siteKey">The key the compiler computed for the declaration.</param>
    /// <returns>The key with the salt of the closed type.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ulong SaltSiteKey(ulong siteKey) => siteKey ^ s_currentTypeKeySalt;

    /// <summary>
    /// The type-key salt that the end of a <c>using</c> sets, around the <c>using</c> of a generic struct whose
    /// <c>Dispose</c> declares shared memory. For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly struct TypeKeyDisposal : IDisposable
    {
        private readonly ulong _salt;

        internal TypeKeyDisposal(ulong salt) => _salt = salt;

        /// <summary>Sets the salt.</summary>
        public void Dispose() => s_currentTypeKeySalt = _salt;
    }

    /// <summary>
    /// Returns a resource whose disposal leaves the type-key scope that a <c>Dispose</c> ran in: a <c>using</c> of it
    /// stands around the <c>using</c> of the struct. For generated code only.
    /// </summary>
    /// <returns>The resource that sets the salt of now again.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TypeKeyDisposal EndTypeKeyScopeAfterDispose() => new(s_currentTypeKeySalt);

    /// <summary>
    /// Returns a resource whose disposal enters the type-key scope of a closed struct: a <c>using</c> of it stands
    /// inside the <c>using</c> of the struct, so that C# disposes it first and the <c>Dispose</c> of the struct runs in
    /// the scope. The body of the <c>using</c> keeps the scope around it. For generated code only.
    /// </summary>
    /// <typeparam name="TKey">The closed generic struct type being disposed.</typeparam>
    /// <returns>The resource that sets the salt of <typeparamref name="TKey"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TypeKeyDisposal BeginTypeKeyScopeBeforeDispose<TKey>()
        where TKey : allows ref struct =>
        new(TypeKeySalt<TKey>.Value);

    /// <summary>
    /// Drops a value where C# takes only a call or an assignment: the head of a <c>for</c>. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void Discard<T>(T value)
        where T : allows ref struct
    {
    }

    /// <summary>
    /// <see cref="Discard{T}"/> for a pointer or a function pointer, which C# does not take as a type argument. For
    /// generated code only.
    /// </summary>
    /// <param name="value">The pointer.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static unsafe void Discard(void* value)
    {
    }

    /// <summary>
    /// Leaves every generic struct constructor scope of the thread (#543): a failed thread whose exception left a
    /// constructor between <see cref="BeginTypeKeyScope{TKey}"/> and <see cref="EndTypeKeyScope{T}"/> must not pass its
    /// salt on to the next thread of the launch. For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void ResetTypeKeyScope() => s_currentTypeKeySalt = 0;

    // Counted in 64 bits: a grid has up to 2^31 - 1 times 65535 times 65535 blocks
    private static long LinearBlockId => ((long)BlockIdxZ * GridDimY + BlockIdxY) * GridDimX + BlockIdxX;

    // The index of the arrays that hold the static and the dynamic shared memory of the current block. Blocks that run
    // in phases (a cooperative kernel) each keep their own, so the index is the block. The other blocks run to their
    // end one after the other and use index 0 in turn: the first use by a block empties what the block before it, which
    // has finished, declared
    private static int CurrentBlockSlot()
    {
        var state = BlockState;
        if (state.BlocksRunInPhases)
        {
            return (int)LinearBlockId;
        }

        var block = LinearBlockId;
        if (state.BlockOwner != block)
        {
            if (state.PerBlockDynamic is { Length: > 0 } && state.PerBlockDynamic[0] is { } shared)
            {
                shared.Cursor = 0;
                shared.RegionCount = 0;
            }

            if (state.PerBlockRegionCount is { Length: > 0 } counts)
            {
                counts[0] = 0;
            }

            state.BlockOwner = block;
        }

        return 0;
    }

    /// <summary>
    /// Ends the grid: releases the dynamic shared memory of the blocks (the next grid allocates its own) and gives the
    /// host thread back the GPU thread context that <c>InitializeGrid</c> found on it, <see cref="IsActive"/> and the
    /// coordinates included.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static void EndGrid()
    {
        var state = BlockState;
        state.PerBlockDynamic = null;
        try
        {
            EndRaceLaunch(state);
        }
        finally
        {
            // The launch that this one interrupted gets its state back whatever the teardown of the detector did
            if (state.SwappedOut is { } outer)
            {
                state.SwappedOut = null;
                t_blockState = outer;
            }

            RestoreThreadState(state.OuterThread);
        }
    }

    /// <summary>
    /// Initializes or resets the shared memory arrays for a grid without dynamic shared memory (a launch with
    /// <c>sharedMemBytes</c> 0).
    /// For generated code only.
    /// </summary>
    /// <param name="totalBlocks">The total number of blocks in the grid.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void InitializeGrid(long totalBlocks) => InitializeGrid(totalBlocks, 0);

    /// <summary>
    /// Initializes or resets the shared memory arrays for the entire grid execution, keeping the dynamic shared memory of
    /// every block for the grid.
    /// For generated code only.
    /// </summary>
    /// <param name="totalBlocks">The total number of blocks in the grid.</param>
    /// <param name="sharedMemBytes">
    /// The dynamic shared memory of each block, the <c>sharedMemBytes</c> of the launch, in which the dynamic declarations
    /// are placed.
    /// </param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void InitializeGrid(long totalBlocks, uint sharedMemBytes) =>
        InitializeGrid(totalBlocks, sharedMemBytes, blocksRunInPhases: true);

    /// <summary>
    /// Initializes or resets the shared memory arrays for the entire grid execution.
    /// For generated code only.
    /// </summary>
    /// <param name="totalBlocks">The total number of blocks in the grid.</param>
    /// <param name="sharedMemBytes">
    /// The dynamic shared memory of each block, the <c>sharedMemBytes</c> of the launch, in which the dynamic declarations
    /// are placed.
    /// </param>
    /// <param name="blocksRunInPhases">
    /// Whether the blocks run in grid phases (a cooperative kernel), so that every block keeps its dynamic shared memory
    /// for the grid; otherwise each block runs to its end, and the blocks use one array in turn.
    /// </param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void InitializeGrid(long totalBlocks, uint sharedMemBytes, bool blocksRunInPhases) =>
        InitializeGrid(totalBlocks, sharedMemBytes, blocksRunInPhases, ranges: default);

    /// <summary>
    /// Initializes or resets the shared memory arrays for the entire grid execution, and hands the memory ranges that the
    /// launch has pinned for its run to the race detector of the managed path. Keeps the GPU thread context of the host
    /// thread for <see cref="EndGrid"/> to give back: a launch that begins while another one steps a GPU thread on this
    /// thread (a static constructor that launches a kernel) must not leave its own context behind.
    /// For generated code only.
    /// </summary>
    /// <param name="totalBlocks">The total number of blocks in the grid.</param>
    /// <param name="sharedMemBytes">
    /// The dynamic shared memory of each block, the <c>sharedMemBytes</c> of the launch, in which the dynamic declarations
    /// are placed.
    /// </param>
    /// <param name="blocksRunInPhases">
    /// Whether the blocks run in grid phases (a cooperative kernel), so that every block keeps its dynamic shared memory
    /// for the grid; otherwise each block runs to its end, and the blocks use one array in turn.
    /// </param>
    /// <param name="ranges">The pinned ranges of the arguments, which stay where they are until the grid ends.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void InitializeGrid(long totalBlocks, uint sharedMemBytes, bool blocksRunInPhases,
        ReadOnlySpan<ManagedRaceRange> ranges)
    {
        // [WHY] Before the state is read, so that a grid that is rejected leaves everything as it was
        ArgumentOutOfRangeException.ThrowIfNegative(totalBlocks);
        // The blocks that run in phases each keep their regions, the other blocks use one set in turn. A grid of blocks
        // that run in phases has its contexts in arrays, so it has at most as many blocks as an array holds
        var slots = blocksRunInPhases ? checked((int)totalBlocks) : (int)Math.Min(totalBlocks, 1);
        // [WHY] A launch that begins while another of this thread is running (a wait of the scheduler that runs it) gets a
        // state of its own, so that it leaves the shared memory and the detector of the waiting launch untouched
        var outer = BlockState;
        var state = outer.Race is { Active: true } ? new ManagedBlockState { SwappedOut = outer } : outer;
        // [WHY] A static constructor that a GPU thread triggers can launch a kernel on this host thread; its launch
        // overwrites the coordinates and ends with IsActive false, so the thread context is taken before any change
        var outerThread = CaptureThreadState();
        state.SharedMemBytes = sharedMemBytes;
        state.BlocksRunInPhases = blocksRunInPhases;
        state.BlockOwner = -1;
        if (state.PerBlockDynamic == null || state.PerBlockDynamic.Length < slots)
        {
            Array.Resize(ref state.PerBlockDynamic, slots);
        }

        for (var block = 0; block < slots; block++)
        {
            if (state.PerBlockDynamic[block] is { } dynamic)
            {
                dynamic.Cursor = 0;
                dynamic.RegionCount = 0;
            }
        }

        if (state.PerBlockRegions == null || state.PerBlockRegionCount == null)
        {
            state.PerBlockRegions = new SharedRegion?[]?[slots];
            state.PerBlockRegionCount = new int[slots];
        }
        else
        {
            if (state.PerBlockRegions.Length < slots)
            {
                Array.Resize(ref state.PerBlockRegions, slots);
                Array.Resize(ref state.PerBlockRegionCount, slots);
            }

            Array.Clear(state.PerBlockRegionCount, 0, slots);
            // The regions themselves are reused by the next grid, so they are not cleared
        }

        // [WHY] Last, so that nothing can throw after them: the state and the detector stay in place until EndGrid ends
        // the launch, and a launch that fails to initialize the grid leaves both as they were for the next one. The
        // thread context changes after them for the same reason: EndGrid does not run for such a launch
        t_blockState = state;
        BeginRaceLaunch(state, ranges);
        state.OuterThread = outerThread;
        s_currentTypeKeySalt = 0;
        // The launch runs as the managed path whatever mode the launch it interrupted ran in
        IsCSharpExecution = false;
        RunsAsManagedFallback = false;
        // A grid that was rejected above is not one the capture counts
        ManagedRaceTally.Current?.RecordRanges(ranges);
    }

    /// <summary>
    /// Returns the shared memory of a <see cref="SharedMemory{T}"/> declaration in the current block, allocating it the
    /// first time the declaration is reached in the block.
    /// For generated code only.
    /// </summary>
    /// <typeparam name="T">The unmanaged element type of the shared memory buffer.</typeparam>
    /// <param name="siteKey">The key that identifies the declaration. The Curius compiler computes it for generated code.</param>
    /// <param name="count">The number of elements to allocate.</param>
    /// <returns>A contiguous <see cref="Span{T}"/> pointing to the shared memory region of the declaration.</returns>
    /// <exception cref="InvalidOperationException">
    /// The grid was not initialized, or the declaration needs more bytes than a managed array holds, which the native CPU
    /// path reports with the same exception when it cannot allocate the buffer.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    /// <remarks>
    /// [WHY] On the GPU a <c>__shared__</c> variable has static storage: one buffer per declaration per block, shared by
    /// every call of the function that declares it, from any call site and by every thread of the block. The buffer is
    /// therefore looked up by the declaration (its key and element type), not by the order of allocations, which differs
    /// between a caller and the device functions it calls and between threads that take different branches. A region
    /// does not move when other declarations are allocated, so the spans of earlier threads stay valid. When the same
    /// declaration is reached again with a larger <paramref name="count"/> (a device function called with a larger
    /// dynamic size), its region grows and keeps its contents, as a CUDA launch sized for the largest call would.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static Span<T> AllocateSharedMemory<T>(ulong siteKey, int count) where T : unmanaged
    {
        if (count < 0)
        {
            ThrowNegativeCount(count, place: null);
        }

        if (count == 0)
        {
            return [];
        }

        var state = BlockState;
        if (state.PerBlockRegions == null || state.PerBlockRegionCount == null)
        {
            throw new InvalidOperationException("Grid not initialized. Call InitializeGrid first.");
        }

        // long: an int count times the element size can pass int.MaxValue and wrap to a small buffer
        var bytes = (long)count * Unsafe.SizeOf<T>();
        if (bytes > Array.MaxLength)
        {
            throw new InvalidOperationException("Curius: the static shared memory of a declaration could not be allocated");
        }

        var byteCount = (int)bytes;
        var typeId = SharedMemoryTypeId<T>.Value;
        var blockId = CurrentBlockSlot();
        var regions = state.PerBlockRegions[blockId] ??= new SharedRegion?[16];
        var regionCount = state.PerBlockRegionCount[blockId];

        for (var i = 0; i < regionCount; i++)
        {
            var region = regions[i];
            if (region == null || region.SiteKey != siteKey || region.TypeId != typeId)
            {
                continue;
            }

            if (byteCount > region.ByteLength)
            {
                GrowRegion(region, byteCount);
            }

            RegisterSharedRegion(state, region, Unsafe.SizeOf<T>());
            return MemoryMarshal.Cast<byte, T>(region.Bytes.AsSpan(0, byteCount));
        }

        if (regionCount == regions.Length)
        {
            Array.Resize(ref regions, regionCount * 2);
            state.PerBlockRegions[blockId] = regions;
        }

        var created = regions[regionCount] ??= new SharedRegion();
        if (created.Bytes.Length < byteCount)
        {
            created.Bytes = GC.AllocateArray<byte>(byteCount, pinned: true);
        }

        created.SiteKey = siteKey;
        created.TypeId = typeId;
        created.ByteLength = byteCount;
        state.PerBlockRegionCount[blockId] = regionCount + 1;

        RegisterSharedRegion(state, created, Unsafe.SizeOf<T>());
        return MemoryMarshal.Cast<byte, T>(created.Bytes.AsSpan(0, byteCount));
    }

    /// <summary>
    /// Returns the region of a dynamic <see cref="SharedMemory{T}"/> declaration (a count that is not a C# constant) in
    /// the current block's dynamic shared memory, placing it the first time the declaration is reached in the block.
    /// For generated code only.
    /// </summary>
    /// <typeparam name="T">The unmanaged element type of the shared memory buffer.</typeparam>
    /// <param name="siteKey">The key that identifies the declaration. The Curius compiler computes it for generated code.</param>
    /// <param name="count">The number of elements of the declaration.</param>
    /// <param name="place">The declaration in the C# source, for the error messages.</param>
    /// <returns>A span over the declaration's region, of <paramref name="count"/> elements.</returns>
    /// <exception cref="InvalidOperationException">
    /// The grid was not initialized, or the region grows after a later region was placed, which CUDA traps.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="count"/> is negative, or the regions do not fit in the launch's <c>sharedMemBytes</c>; CUDA
    /// reports both with the same exception.
    /// </exception>
    /// <remarks>
    /// The rules are those of the CUDA placement and of the native CPU path (#544): regions are placed in the order the
    /// threads of the block first reach the declarations, each aligned to 16 bytes; a region that is still the last one
    /// grows in place; a growing region with a later region after it is an error, never a copy.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static Span<T> AllocateDynamicSharedMemory<T>(ulong siteKey, int count, string place) where T : unmanaged
    {
        // Before anything is placed, as on CUDA and the native path
        if (count < 0)
        {
            ThrowNegativeCount(count, place);
        }

        var state = BlockState;
        if (state.PerBlockDynamic == null)
        {
            throw new InvalidOperationException("Grid not initialized. Call InitializeGrid first.");
        }

        var block = state.PerBlockDynamic[CurrentBlockSlot()] ??= new DynamicSharedMemory();
        var bytes = (ulong)count * (ulong)Unsafe.SizeOf<T>();
        var index = FindDynamicRegion(block, siteKey);
        if (index < 0)
        {
            if (block.RegionCount == 0 && block.Bytes.Length < state.SharedMemBytes)
            {
                // The first region of the block in this grid: the array is allocated before any span into it is handed out
                block.Bytes = GC.AllocateArray<byte>((int)state.SharedMemBytes, pinned: true);
            }

            if (block.RegionCount == block.Regions.Length)
            {
                var regions = block.Regions;
                Array.Resize(ref regions, block.RegionCount * 2);
                block.Regions = regions;
            }

            index = block.RegionCount++;
            var offset = (block.Cursor + DynamicRegionAlignment - 1) & ~(DynamicRegionAlignment - 1);
            block.Regions[index] = new DynamicRegion { SiteKey = siteKey, Offset = offset, Size = 0 };
            // An empty region ends at its own offset and stays the last one until another region is placed
            block.Cursor = offset;
        }

        ref var region = ref block.Regions[index];
        if (bytes > region.Size)
        {
            if (region.Offset + region.Size != block.Cursor)
            {
                throw new InvalidOperationException($"Curius: a shared memory declaration grew after a later declaration ({place})");
            }

            ulong limit = state.SharedMemBytes;
            if (bytes > limit || region.Offset + bytes > limit)
            {
                throw new ArgumentOutOfRangeException(null,
                    $"Curius: dynamic shared memory exceeds sharedMemBytes ({place} needs {bytes} bytes at offset {region.Offset}; sharedMemBytes is {limit})");
            }

            region.Size = bytes;
            block.Cursor = region.Offset + bytes;
        }

        RegisterDynamicRegion(state, block.Bytes, ref region, Unsafe.SizeOf<T>());
        return MemoryMarshal.Cast<byte, T>(block.Bytes.AsSpan((int)region.Offset, (int)bytes));
    }

    // The message of every path (the native prelude and CUDA's __curius_dsmem_place); CUDA has no count or place to add
    private static void ThrowNegativeCount(int count, string? place) =>
        throw new ArgumentOutOfRangeException(null, place == null
            ? $"Curius: the count of a shared memory declaration is negative ({count})"
            : $"Curius: the count of a shared memory declaration is negative ({count}, {place})");

    /// <summary>
    /// Returns the region of a dynamic <see cref="SharedMemory{T}"/> declaration that the current block has already placed,
    /// or an empty span when the declaration was not reached yet; places nothing.
    /// For generated code only.
    /// </summary>
    /// <typeparam name="T">The unmanaged element type of the shared memory buffer.</typeparam>
    /// <param name="siteKey">The key that identifies the declaration. The Curius compiler computes it for generated code.</param>
    /// <returns>A span over the placed region (the size it was placed with), or an empty span.</returns>
    /// <remarks>
    /// [WHY] A state machine declares its <see cref="SharedMemory{T}"/> locals again at the start of every resume (a span
    /// cannot live in the context). That redeclaration only finds the region; the declaration itself places it, where the
    /// kernel reaches it, so the regions are placed in the order of the CUDA placement.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    // ReSharper disable once UnusedMember.Global -- Public API for code generators
    public static Span<T> FindDynamicSharedMemory<T>(ulong siteKey) where T : unmanaged
    {
        if (BlockState.PerBlockDynamic?[CurrentBlockSlot()] is not { } block)
        {
            return [];
        }

        var index = FindDynamicRegion(block, siteKey);
        if (index < 0)
        {
            return [];
        }

        var region = block.Regions[index];
        return MemoryMarshal.Cast<byte, T>(block.Bytes.AsSpan((int)region.Offset, (int)region.Size));
    }

    /// <summary>
    /// Returns whether <paramref name="address"/> lies in a static or dynamic <see cref="SharedMemory{T}"/> buffer of the
    /// current block (#868). Used by <see cref="ManagedAtomics.Add(ref float, float)"/> to distinguish shared memory
    /// (subnormals preserved) from global memory (subnormals flushed to sign-preserving zero), as PTX <c>atom.add.f32</c>
    /// does.
    /// </summary>
    internal static unsafe bool IsSharedMemoryAddress<T>(ref T address) where T : unmanaged
    {
        var state = BlockState;
        var addr = (nuint)Unsafe.AsPointer(ref address);
        var block = LinearBlockId;
        // A block that runs to its end has shared memory only once it has reached a declaration: until then the regions
        // are those of the block before it
        if (!state.BlocksRunInPhases && state.BlockOwner != block)
        {
            return false;
        }

        var blockId = state.BlocksRunInPhases ? (int)block : 0;
        if (state.PerBlockRegions is { } blockRegions &&
            state.PerBlockRegionCount is { } regionCounts &&
            (uint)blockId < (uint)blockRegions.Length &&
            (uint)blockId < (uint)regionCounts.Length &&
            blockRegions[blockId] is { } regions)
        {
            var count = regionCounts[blockId];
            for (var i = 0; i < count; i++)
            {
                if (regions[i] is { } region &&
                    ContainsAddress(region.Bytes, (nuint)region.ByteLength, addr))
                {
                    return true;
                }
            }
        }

        if (state.PerBlockDynamic is { Length: > 0 } dynamicBlocks)
        {
            if ((uint)blockId < (uint)dynamicBlocks.Length &&
                dynamicBlocks[blockId] is { RegionCount: > 0 } dyn &&
                ContainsAddress(dyn.Bytes, (nuint)dyn.Cursor, addr))
            {
                return true;
            }
        }

        return false;
    }

    private static unsafe bool ContainsAddress(byte[] bytes, nuint length, nuint addr)
    {
        if (length == 0 || (nuint)bytes.Length < length)
        {
            return false;
        }

        var start = (nuint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(bytes));
        return addr >= start && addr - start < length;
    }

    private static int FindDynamicRegion(DynamicSharedMemory block, ulong siteKey)
    {
        for (var i = 0; i < block.RegionCount; i++)
        {
            if (block.Regions[i].SiteKey == siteKey)
            {
                return i;
            }
        }

        return -1;
    }

    // [WHY] The generated code declares a SharedMemory<T> again on every resume and a span cannot live across a barrier
    // (CURI0039), so a span into the old array is not read once the region moves. A buffer kept from an earlier grid that
    // already fits is used in place.
    private static void GrowRegion(SharedRegion region, int byteCount)
    {
        if (region.Bytes.Length < byteCount)
        {
            var grown = GC.AllocateArray<byte>(byteCount, pinned: true);
            region.Bytes.AsSpan(0, region.ByteLength).CopyTo(grown);
            region.Bytes = grown;
        }

        region.ByteLength = byteCount;
    }
}
