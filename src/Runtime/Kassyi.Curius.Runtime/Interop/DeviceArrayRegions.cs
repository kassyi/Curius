using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// The device regions that one CUDA launch allocates for the arrays and views it copies, one region per host array or
/// shared view: the array arguments, the arrays and views that struct arguments hold, and the arrays that converted
/// elements hold.
/// </summary>
/// <remarks>
/// In C# two holders of the same array (two arguments, two fields, an argument and a field) refer to one object, so a
/// write through one of them is seen through the others. The launcher and the generated <c>Marshal_</c> methods
/// therefore look an array up here by reference identity before they copy it, and give every holder the region of its
/// first copy (#707, #721). A view held in a struct field that overlaps another argument shares that group's region by
/// pinned address and byte length (<see cref="AddSharedView"/>, <see cref="TryGetViewRegion{T}"/>, #1849). An array
/// argument copies its region back only once (<see cref="TryClaimCopyBack"/>). The launcher frees each owned region
/// once after the launch (<see cref="Free"/>). A launch whose only holders are array arguments compares them pairwise
/// instead and has no table.
/// </remarks>
public sealed class DeviceArrayRegions : ILaunchArrayRegions
{
    // [WHY] Up to this many arrays a scan is cheaper than building an index
    internal const int ScanLimit = 8;

    // [WHY] The parameter at ordinal n gives an empty argument the index n + 1 (CuriusArrayProxy.EmptyArrayDataStride),
    // and the parameter space bounds n below 32,765, so the indexes from 32,768 are no parameter's. The limit keeps
    // every address below 17 MiB, where no allocation lies, as the addresses of the parameters do
    internal const int FirstEmptyArrayIndex = 32_768;

    /// <summary>The number of empty arrays in one launch that <see cref="ShareEmptyArray"/> gives addresses of their own.</summary>
    internal const int EmptyArrayLimit = 32_768;

    // Created on the first Add, so that a launch whose arrays are all null or empty allocates only this object
    private List<IntPtr>? _regions;
    private Dictionary<object, Entry>? _byArray;
    // The first array recorded at each region, built only when a launch with many arrays looks a region up
    private Dictionary<IntPtr, object>? _byRegion;
    private List<(IntPtr HostAddress, nint ByteLength, IntPtr Region)>? _sharedViews;
    private string? _unresolvedField;
    private string? _reassignedViewField;
    // The writable views recorded before the launch (RecordView), created on the first one
    private LaunchViewRecords? _views;
    private int _emptyArrayCount;

    /// <summary>Gets the region already allocated for <paramref name="array"/> in this launch.</summary>
    /// <param name="array">The host array, compared by reference.</param>
    /// <param name="region">The device region of <paramref name="array"/>, or <see cref="IntPtr.Zero"/>.</param>
    /// <returns>Whether <paramref name="array"/> already has a region.</returns>
    public bool TryGetRegion(object array, out IntPtr region)
    {
        if (_byArray is not null && _byArray.TryGetValue(array, out var entry))
        {
            region = entry.Region;
            return true;
        }

        region = IntPtr.Zero;
        return false;
    }

    /// <summary>Records the region allocated for <paramref name="array"/>, which <see cref="Free"/> releases.</summary>
    /// <param name="array">The host array, compared by reference.</param>
    /// <param name="region">The device region that holds the copy of <paramref name="array"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="array"/> already has a region.</exception>
    public void Add(object array, IntPtr region)
    {
        _byArray ??= new Dictionary<object, Entry>(ReferenceEqualityComparer.Instance);
        _byArray.Add(array, new Entry(region));
        // [WHY] The generated launchers record every array before the launch and look fields up only after it, so the
        // index does not exist yet here; it is kept up to date anyway, so that the order of the calls cannot matter
        _byRegion?.TryAdd(region, array);
        (_regions ??= []).Add(region);
    }

    /// <summary>
    /// Records a region that this launch allocated for a view that no array identity names (the slice that a
    /// <c>Memory&lt;T&gt;</c> or <c>ArraySegment&lt;T&gt;</c> field covers), which <see cref="Free"/> releases.
    /// </summary>
    /// <param name="region">The device region.</param>
    public void AddOwned(IntPtr region) => (_regions ??= []).Add(region);

    /// <summary>
    /// Records a region that another owner allocated and frees for <paramref name="array"/>: the region of a group
    /// of overlapping arguments (<see cref="HostAliasGroups"/>), so that a struct field that holds the same array
    /// takes it. Two <c>T[]</c> arguments that are one array record it once: both start the group's region at the
    /// same address.
    /// </summary>
    /// <param name="array">The host array, compared by reference.</param>
    /// <param name="region">The device address of the array's first element.</param>
    public void AddShared(object array, IntPtr region)
    {
        _byArray ??= new Dictionary<object, Entry>(ReferenceEqualityComparer.Instance);
        if (_byArray.TryAdd(array, new Entry(region)))
        {
            // [WHY] As in Add: unreached by the generated launchers, kept so that the order of the calls cannot matter
            _byRegion?.TryAdd(region, array);
        }
    }

    /// <summary>
    /// Gets the device address of the empty array <paramref name="array"/> for one of its holders: the address that an
    /// earlier holder in this launch gave the same array, or else <paramref name="address"/>, which is recorded for the
    /// holders that follow. A holder that proposes the plain <see cref="CuriusArrayProxy.EmptyArrayData"/> (a struct
    /// field, an argument of a launch without a <c>ref</c> / <c>out</c> array) gets an address of the array's own instead.
    /// </summary>
    /// <param name="array">The empty host array, compared by reference.</param>
    /// <param name="address">The address this holder would give the array.</param>
    /// <returns>The address of the array on the device.</returns>
    /// <remarks>
    /// An empty array has no region, only an address that is never dereferenced. In C# two empty arrays are two objects
    /// and one empty array held twice is one, so the device compares them as C# does, and the launcher finds the array
    /// that the kernel assigned by its address (<see cref="TryFindArray{T}"/>, <see cref="TryFindWhole{T}"/>). The
    /// addresses of their own lie past those of the parameters (<see cref="CuriusArrayProxy.EmptyArrayDataStride"/>);
    /// past 32,768 such arrays a launch gives the plain address to the rest, which then share it.
    /// <see cref="Free"/> releases nothing for them.
    /// </remarks>
    public IntPtr ShareEmptyArray(object array, IntPtr address)
    {
        _byArray ??= new Dictionary<object, Entry>(ReferenceEqualityComparer.Instance);
        ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(_byArray, array, out var exists);
        if (exists)
        {
            return entry.Region;
        }

        if (address == CuriusArrayProxy.EmptyArrayData && _emptyArrayCount < EmptyArrayLimit)
        {
            address = CuriusArrayProxy.EmptyArrayData +
                CuriusArrayProxy.EmptyArrayDataStride * (FirstEmptyArrayIndex + _emptyArrayCount++);
        }

        entry = new Entry(address);
        // [WHY] As in Add: kept up to date, so that the order of the calls cannot matter
        _byRegion?.TryAdd(address, array);
        return address;
    }

    /// <summary>
    /// Records a region that another owner allocated and frees for a view held in a struct field
    /// (<see cref="HostAliasGroups"/>), keyed by pinned host address and byte length while the launcher's
    /// <see cref="HostAliasHeldArrays"/> keeps the view pinned.
    /// </summary>
    /// <param name="hostAddress">The pinned start address of the view.</param>
    /// <param name="byteLength">The length of the view in bytes.</param>
    /// <param name="region">The device address of the view's first element.</param>
    public void AddSharedView(IntPtr hostAddress, nint byteLength, IntPtr region)
    {
        _sharedViews ??= [];
        var entry = (hostAddress, byteLength, region);
        if (!_sharedViews.Contains(entry))
        {
            _sharedViews.Add(entry);
        }
    }

    /// <summary>
    /// Gets the shared group region recorded for <paramref name="view"/> by its pinned host address and byte length.
    /// </summary>
    /// <param name="view">The view's span, pinned during lookup.</param>
    /// <param name="region">The device region of the view, or <see cref="IntPtr.Zero"/>.</param>
    /// <typeparam name="T">The element type of the view.</typeparam>
    /// <returns>Whether <paramref name="view"/> has a shared group region.</returns>
    public unsafe bool TryGetViewRegion<T>(ReadOnlySpan<T> view, out IntPtr region)
    {
        if (_sharedViews is null || view.IsEmpty || RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            region = IntPtr.Zero;
            return false;
        }

        fixed (byte* ptr = &Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(view)))
        {
            var hostAddress = (IntPtr)ptr;
            var byteLength = (nint)view.Length * Unsafe.SizeOf<T>();
            foreach (var entry in _sharedViews)
            {
                if (entry.HostAddress == hostAddress && entry.ByteLength == byteLength)
                {
                    region = entry.Region;
                    return true;
                }
            }
        }

        region = IntPtr.Zero;
        return false;
    }

    /// <summary>
    /// Claims the copy of <paramref name="array"/> back to the host for the caller, so that an array that several
    /// arguments hold is copied back once.
    /// </summary>
    /// <param name="array">The host array, compared by reference.</param>
    /// <returns>
    /// <see langword="true"/> for the first claim of a recorded array, and for an array without a region; otherwise
    /// <see langword="false"/>.
    /// </returns>
    public bool TryClaimCopyBack(object array)
    {
        if (_byArray is null)
        {
            return true;
        }

        ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(_byArray, array);
        if (Unsafe.IsNullRef(ref entry))
        {
            return true;
        }

        if (entry.CopiedBack)
        {
            return false;
        }

        entry.CopiedBack = true;
        return true;
    }

    /// <inheritdoc />
    /// <remarks>
    /// An empty array has no region: it is the address that <see cref="ShareEmptyArray"/> recorded for it, or
    /// <see cref="CuriusArrayProxy.EmptyArrayData"/>.
    /// </remarks>
    public bool TryGetData(object array, IntPtr preferred, out IntPtr data)
    {
        if (TryGetRegion(array, out data))
        {
            return true;
        }

        if (array is Array { Length: 0 })
        {
            data = CuriusArrayProxy.EmptyArrayData;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public bool TryFindArray<T>(CuriusArrayProxy value, int elementSize, [NotNullWhen(true)] out T[]? array,
        out int offset)
    {
        if (_byArray is not null)
        {
            foreach (var pair in _byArray)
            {
                if (pair.Key is T[] candidate &&
                    (offset = ArrayReferenceMatch.OffsetIn(value, pair.Value.Region, candidate.Length, elementSize)) >= 0)
                {
                    array = candidate;
                    return true;
                }
            }
        }

        array = null;
        offset = -1;
        return false;
    }

    /// <inheritdoc />
    public bool TryFindWhole<T>(CuriusArrayProxy value, [NotNullWhen(true)] out T[]? array)
    {
        if (_byArray is not null)
        {
            if (_byArray.Count <= ScanLimit)
            {
                return TryScanWhole(value, out array);
            }

            if (_byRegion is null)
            {
                _byRegion = new Dictionary<IntPtr, object>(_byArray.Count);
                // [WHY] The first array at a region wins, as in TryScanWhole: _byArray is only added to and cleared,
                // never removed from, so it enumerates in the order the arrays were recorded. A Remove would break
                // that agreement
                foreach (var pair in _byArray)
                {
                    _byRegion.TryAdd(pair.Value.Region, pair.Key);
                }
            }

            if (_byRegion.TryGetValue(value.Data, out var first))
            {
                if (first is T[] candidate && candidate.Length == value.Length)
                {
                    array = candidate;
                    return true;
                }

                // [WHY] Another array that the launch passed at the same region is still a match; only a lookup that
                // finds no whole array there pays for the scan
                return TryScanWhole(value, out array);
            }
        }

        array = null;
        return false;
    }

    // The array recorded at value's region with value's length, found by visiting every array
    private bool TryScanWhole<T>(CuriusArrayProxy value, [NotNullWhen(true)] out T[]? array)
    {
        if (_byArray is not null)
        {
            foreach (var pair in _byArray)
            {
                if (pair.Key is T[] candidate && pair.Value.Region == value.Data && candidate.Length == value.Length)
                {
                    array = candidate;
                    return true;
                }
            }
        }

        array = null;
        return false;
    }

    /// <inheritdoc />
    public void RecordView(object owner, int start, int length, IntPtr data) =>
        (_views ??= new LaunchViewRecords()).Record(owner, start, length, data);

    /// <inheritdoc />
    public bool TryGetViewData(object owner, int start, int length, IntPtr preferred, out IntPtr data)
    {
        if (_views is null)
        {
            data = IntPtr.Zero;
            return false;
        }

        return _views.TryGet(owner, start, length, preferred, out data);
    }

    /// <inheritdoc />
    public void MarkUnresolved(string field) => _unresolvedField ??= field;

    /// <inheritdoc />
    public void MarkViewReassigned(string field) => _reassignedViewField ??= field;

    /// <inheritdoc />
    public void ThrowIfUnresolved(string kernel)
    {
        if (_unresolvedField is { } field)
        {
            throw ArrayReferenceMatch.FieldNotAnArgument(kernel, field);
        }

        if (_reassignedViewField is { } viewField)
        {
            throw ArrayReferenceMatch.ViewFieldReassigned(kernel, viewField);
        }
    }

    /// <summary>Frees every recorded region on <paramref name="hStream"/> and forgets them.</summary>
    /// <param name="hStream">The stream of the launch.</param>
    public void Free(IntPtr hStream)
    {
        if (_regions is not null)
        {
            foreach (var region in _regions)
            {
                // [WHY] Runs in the launcher's finally block: a failed free must not hide the launch's own exception
                _ = RelaxedDriverCalls.MemFreeAsync(region, hStream);
            }

            _regions.Clear();
        }

        _byArray?.Clear();
        // [WHY] Each generated launch creates its own table and frees it once, so it is never used again; the index
        // is dropped anyway, so that a table used after Free finds only what it records afterwards
        _byRegion = null;
        _sharedViews?.Clear();
        _views?.Clear();
        _unresolvedField = null;
        _reassignedViewField = null;
        _emptyArrayCount = 0;
    }

    // The region of one host array, and whether an array argument already copied it back
    private struct Entry(IntPtr region)
    {
        public readonly IntPtr Region = region;
        public bool CopiedBack;
    }
}
