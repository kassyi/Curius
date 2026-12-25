namespace Kassyi.Curius.Core;

// How each thread of a block called each warp collective, for the check of the lanes that have exited
// (ManagedGpuContext.CheckExitedLanes); the lanes meet without it. A thread that has exited keeps its entries until the
// block ends. The native CPU prelude keeps the same in the frames of a thread (__curius_warp_call).
internal sealed class ManagedWarpCalls
{
    // The mask the thread passed last and the passes of the loops around that call (the first KeyDepth keys). A thread that
    // never reached the call has Used false
    internal struct Call
    {
        internal bool Used;
        internal uint Mask;
        internal int KeyDepth;
        internal ManagedGpuContext.WarpKeyBuffer Keys;

        internal readonly bool IsInPass(ReadOnlySpan<ulong> keys) =>
            KeyDepth == keys.Length && ((ReadOnlySpan<ulong>)Keys)[..keys.Length].SequenceEqual(keys);
    }

    // The place of each call in _calls, which holds one entry per thread of the block for it
    private readonly Dictionary<ManagedGpuContext.WarpInstance, int> _places = new();

    private Call[] _calls = [];

    private int _threads = ManagedGpuContext.MaxThreadsPerBlock;

    // The call recorded last and its place, or -1: the lanes of a warp reach the same call one after another
    private ManagedGpuContext.WarpInstance _lastInstance;

    private int _lastPlace = -1;

    // Forgets every call, for a block of that many threads. The arrays are kept for it
    internal void Clear(int threads)
    {
        Array.Clear(_calls, 0, _places.Count * _threads);
        _places.Clear();
        _lastPlace = -1;
        _threads = threads;
    }

    // The keys are the first depth ones, or all that a thread keeps when the passes of the call are not known
    internal void Record(int tid, in ManagedGpuContext.WarpInstance instance, uint mask, int depth,
        ReadOnlySpan<ulong> keys)
    {
        if (_lastPlace < 0 || _lastInstance != instance)
        {
            _lastPlace = GetPlace(instance);
            _lastInstance = instance;
        }

        ref var call = ref _calls[_lastPlace * _threads + tid];
        call.Used = true;
        call.Mask = mask;
        call.KeyDepth = depth;
        keys.CopyTo(call.Keys);
    }

    private int GetPlace(in ManagedGpuContext.WarpInstance instance)
    {
        if (!_places.TryGetValue(instance, out var place))
        {
            place = _places.Count;
            if ((place + 1) * _threads > _calls.Length)
            {
                Array.Resize(ref _calls, Math.Max(2 * _calls.Length, (place + 1) * _threads));
            }

            _places.Add(instance, place);
        }

        return place;
    }

    internal Call Find(int tid, in ManagedGpuContext.WarpInstance instance) =>
        _places.TryGetValue(instance, out var place) ? _calls[place * _threads + tid] : default;
}
