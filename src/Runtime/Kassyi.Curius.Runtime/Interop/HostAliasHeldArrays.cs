using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// The arrays and views that the struct arguments of a launch hold in their fields, which the launcher compares by
/// address with its other arguments beside <see cref="HostAliasGroups"/>: a slice of an array or view that a struct
/// argument holds is one memory with it, as in C#, but a <c>Span&lt;T&gt;</c> or view does not name an array
/// object, so it must be found by its address.
/// </summary>
/// <remarks>
/// The generated <c>AliasHeldArrays_</c> methods add the arrays (<see cref="Add{T}"/>) and views
/// (<see cref="AddView{T}"/>) of each struct argument, <see cref="Pin"/> pins them for the launch, and every method
/// that takes the range list takes the one of <see cref="Combine(ReadOnlySpan{nint})"/>, which appends one entry per
/// held array or view to the entries of the arguments. A held array or view that lands in a group takes the group's
/// region (<see cref="AddRegions"/>), or on the CPU the group's buffer of converted elements
/// (<see cref="AddStagedRegions"/>), so the <c>Marshal_</c> of its struct finds it instead of allocating another one.
/// The launcher calls <see cref="Free"/> in its <c>finally</c> block.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class HostAliasHeldArrays
{
    // The first conversion number of a held element type that the launcher gave no number (MapConversion): it has no
    // conversion for it, so a group that holds such elements is reported
    internal const int HeldConversionKey = 1000;

    private readonly List<HeldEntry> _entries = [];
    // [WHY] PinnedGCHandle also pins an array whose elements hold references, which GCHandle.Alloc refuses. The address
    // is only compared and offset; the elements are read and written as managed elements, never as bytes
    private readonly List<PinnedGCHandle<object>> _pins = [];
    private readonly List<MemoryHandle> _viewPins = [];
    private List<IDisposable>? _viewHolders;
    private readonly List<string> _convertedTypes = [];
    private Dictionary<Type, (int Key, int DeviceSize)>? _mappedConversions;
    private nint[] _heldRanges = [];
    private byte[] _heldTraits = [];
    private int[] _heldCudaAlignments = [];
    private string _heldNames = "";
    private nint[]? _combined;

    // The copies of groups whose elements still hold the caller's arrays (ShareCopies)
    private List<Action>? _elementCopies;

    // The member number of the first entry (ShareCopies)
    private int _firstMember;

    // Gives the held array or view the copy of its group, typed by its element type, and returns the pinned address of
    // the entry in that copy when its group is converted, whose conversion then reads the copy; otherwise 0
    private delegate nint CopySharer(HostAliasHeldArrays owner, HostAliasGroups? groups, int member,
        ReadOnlySpan<nint> ranges, HostArrayCopies copies, ref HeldEntry entry);

    private enum ShareEntryKind
    {
        WholeArray,
        TypedArrayView,
        MemoryView,
    }

    private struct HeldEntry
    {
        public Array? Array;
        public nint Address;
        public nint Length;
        public nint HostSize;
        public nint DeviceSize;
        public nint Alignment;
        public int CudaAlignment;
        public int Conversion;
        public bool CopiesBack;
        public bool ReadOnly;

        // Whether the entry is compared with the others (HasDeviceForm)
        public bool IsCompared;

        // A read-only view that a copied-back argument holds: its elements stay as they are, and the arrays that they
        // hold go back to the caller
        public bool ElementArraysCopyBack;
        public bool RequiresTypedArray;
        public CopySharer Sharer;

        // The CopyArrays_ of the element (HostArrayElementCopy<T>), for elements that hold arrays
        public Delegate? CopyArrays;
    }

    /// <summary>The number of arrays and views held.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Whether the argument whose arrays and views are being added copies them back to the caller. An array or view
    /// that two arguments hold is copied back when either does (provided the view itself is writable).
    /// </summary>
    public bool CopiesBack { get; set; }

    /// <summary>
    /// Whether the kernel can write the views of the argument whose arrays and views are being added, though they are
    /// read-only (<c>ReadOnlyMemory&lt;T&gt;</c>): it pins them or takes their address. They are then compared as
    /// writable views, so a read-only view of the same memory shares their copy and sees the writes.
    /// </summary>
    public bool ViewsMayBeWritten { get; set; }

    /// <summary>
    /// Maps a converted host element type to the launcher's conversion key and device element size, so that a held
    /// array or view of that element shares a group with a candidate parameter of the same element type.
    /// </summary>
    /// <param name="hostElement">The host element type.</param>
    /// <param name="key">The launcher's conversion key for <paramref name="hostElement"/>.</param>
    /// <param name="deviceSize">The element size on the device.</param>
    public void MapConversion(Type hostElement, int key, int deviceSize)
    {
        ArgumentNullException.ThrowIfNull(hostElement);
        (_mappedConversions ??= [])[hostElement] = (key, deviceSize);
    }

    /// <summary>
    /// Adds an array that a struct argument holds. A null or empty array and an array that was added already (two
    /// fields that hold one array) are left out. Elements that hold references always count as converted: the device
    /// never reads their bytes. Those that the launcher cannot convert (arrays or views as elements) overlap nothing.
    /// </summary>
    /// <param name="array">The array held in a field.</param>
    /// <param name="deviceAlignment">The device alignment of the element.</param>
    /// <param name="deviceSize">The size of the element on the device; 0 when it is the host size.</param>
    /// <param name="converted">Whether the host and device layouts of the element differ.</param>
    /// <param name="cudaAlignment">
    /// The alignment of the element on CUDA when it differs from <paramref name="deviceAlignment"/> (a CPU launcher);
    /// 0 when it is the same.
    /// </param>
    /// <param name="copyArrays">
    /// The generated <c>CopyArrays_</c> of an element that holds arrays (a CPU launcher), for the copy of a group of
    /// <c>[In]</c> arguments; otherwise null.
    /// </param>
    /// <typeparam name="T">The element type.</typeparam>
    public void Add<T>(T[]? array, int deviceAlignment, int deviceSize = 0, bool converted = false,
        int cudaAlignment = 0, HostArrayElementCopy<T>? copyArrays = null)
    {
        if (array is null || array.Length == 0)
        {
            return;
        }

        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Array is { } existing && ReferenceEquals(existing, array))
            {
                CollectionsMarshal.AsSpan(_entries)[i].CopiesBack |= CopiesBack;
                return;
            }
        }

        var hostSize = Unsafe.SizeOf<T>();
        var (conversionKey, resolvedDeviceSize) = ResolveConversion(typeof(T), deviceSize, hostSize,
            converted || RuntimeHelpers.IsReferenceOrContainsReferences<T>());
        _entries.Add(new HeldEntry
        {
            Array = array,
            Length = (nint)array.Length * hostSize,
            HostSize = hostSize,
            DeviceSize = resolvedDeviceSize,
            Alignment = deviceAlignment,
            CudaAlignment = cudaAlignment == 0 ? deviceAlignment : cudaAlignment,
            Conversion = conversionKey,
            CopiesBack = CopiesBack,
            IsCompared = HasDeviceForm<T>(converted),
            Sharer = ShareCopy<T>,
            CopyArrays = copyArrays
        });
    }

    /// <summary>
    /// Adds a non-array view (<c>Memory&lt;T&gt;</c>, <c>ReadOnlyMemory&lt;T&gt;</c>, <c>ArraySegment&lt;T&gt;</c>,
    /// <c>ImmutableArray&lt;T&gt;</c>) that a struct argument holds. An empty view is left out; every other view is
    /// pinned and kept as its own entry so that identical views form a group in <see cref="HostAliasGroups"/> and
    /// register their element type in <see cref="HostArrayCopies"/>. Elements that hold references always count as
    /// converted, as in <see cref="Add{T}"/>.
    /// </summary>
    /// <param name="view">The view held in a field.</param>
    /// <param name="writable">Whether the view itself is writable (<see langword="false"/> for read-only views).</param>
    /// <param name="deviceAlignment">The device alignment of the element.</param>
    /// <param name="deviceSize">The size of the element on the device; 0 when it is the host size.</param>
    /// <param name="converted">Whether the host and device layouts of the element differ.</param>
    /// <param name="requiresTypedArray">
    /// Whether the view's container (<c>ArraySegment&lt;T&gt;</c>, <c>ImmutableArray&lt;T&gt;</c>) requires a typed
    /// array copy on the CPU.
    /// </param>
    /// <param name="cudaAlignment">
    /// The alignment of the element on CUDA when it differs from <paramref name="deviceAlignment"/> (a CPU launcher);
    /// 0 when it is the same.
    /// </param>
    /// <param name="copyArrays">As for <see cref="Add{T}"/>.</param>
    /// <typeparam name="T">The element type.</typeparam>
    public void AddView<T>(ReadOnlyMemory<T> view, bool writable, int deviceAlignment, int deviceSize = 0,
        bool converted = false, bool requiresTypedArray = false, int cudaAlignment = 0,
        HostArrayElementCopy<T>? copyArrays = null)
    {
        if (view.IsEmpty)
        {
            return;
        }

        var hostSize = Unsafe.SizeOf<T>();
        var (conversionKey, resolvedDeviceSize) = ResolveConversion(typeof(T), deviceSize, hostSize,
            converted || RuntimeHelpers.IsReferenceOrContainsReferences<T>());
        _entries.Add(new HeldEntry
        {
            Address = PinView(view),
            Length = (nint)view.Length * hostSize,
            HostSize = hostSize,
            DeviceSize = resolvedDeviceSize,
            Alignment = deviceAlignment,
            CudaAlignment = cudaAlignment == 0 ? deviceAlignment : cudaAlignment,
            Conversion = conversionKey,
            CopiesBack = CopiesBack && writable,
            ElementArraysCopyBack = CopiesBack && !writable,
            ReadOnly = !writable && !ViewsMayBeWritten,
            IsCompared = HasDeviceForm<T>(converted),
            RequiresTypedArray = requiresTypedArray,
            Sharer = ShareCopyView<T>,
            CopyArrays = copyArrays
        });
    }

    // Whether the device reads the elements as they are or the launcher converts them
    // [WHY] The launcher has no conversion for an element that is an array or a view itself (Memory<int[]>), so a group
    // of them could only be reported, also on the managed path, where the holders view the caller's memory. The native
    // and CUDA launchers still fail on overlapping views of such elements
    private bool HasDeviceForm<T>(bool converted) =>
        converted ||
        !RuntimeHelpers.IsReferenceOrContainsReferences<T>() ||
        _mappedConversions?.ContainsKey(typeof(T)) == true;

    // The address of the array's first element, pinned until Free
    private unsafe nint PinArray(Array array)
    {
        _pins.Add(new PinnedGCHandle<object>(array));
        return (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(array));
    }

    // The address of the view's first element, pinned until Free
    // [WHY] Memory<T>.Pin refuses an array whose elements hold references, as GCHandle does, so the array behind such a
    // view is pinned itself. A memory manager may not support Pin, as managed code can use its span without; its memory is
    // then held another way, as an address that may move would miss an overlap
    private unsafe nint PinView<T>(ReadOnlyMemory<T> view)
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() &&
            MemoryMarshal.TryGetArray(view, out var segment) && segment.Array is { } array)
        {
            return PinArray(array) + ((nint)segment.Offset * Unsafe.SizeOf<T>());
        }

        try
        {
            var handle = view.Pin();
            _viewPins.Add(handle);
            return (nint)handle.Pointer;
        }
        catch (Exception)
        {
            // Whatever the owner throws, the launch needs only an address that stays
            (_viewHolders ??= []).Add(new HostAliasViewHolder<T>(view, out var address));
            return address;
        }
    }

    private (int Key, nint DeviceSize) ResolveConversion(Type element, int deviceSize, nint hostSize, bool converted)
    {
        if (!converted)
        {
            return (0, deviceSize == 0 ? hostSize : deviceSize);
        }

        if (_mappedConversions is not null && _mappedConversions.TryGetValue(element, out var mapped))
        {
            return (mapped.Key, deviceSize == 0 ? mapped.DeviceSize : deviceSize);
        }

        return (GetConversionKey(element), deviceSize == 0 ? hostSize : deviceSize);
    }

    // The conversion number of an element type, numbered on its first use
    private int GetConversionKey(Type element)
    {
        var name = element.FullName ?? element.Name;
        var index = _convertedTypes.IndexOf(name);
        if (index < 0)
        {
            index = _convertedTypes.Count;
            _convertedTypes.Add(name);
        }

        return HeldConversionKey + index;
    }

    // A copy that starts at the array and covers it is the array's copy; a group of writers and a writable array in no
    // group have none, and their holders then use the array itself, as they use the memory that the writer writes
    private static nint ShareCopy<T>(HostAliasHeldArrays owner, HostAliasGroups? groups, int member,
        ReadOnlySpan<nint> ranges, HostArrayCopies copies, ref HeldEntry entry)
    {
        if (entry.Array is not { } held)
        {
            return 0;
        }

        if (groups is null || !groups.IsMember(member))
        {
            copies.Keep(held);
            return 0;
        }

        var isFirst = !HasCopy(groups, member);
        if (!HostAliasCopies.TryGetHostCopy<T>(groups, member, ranges, out var copy, out var start))
        {
            copies.Keep(held);
            return 0;
        }

        owner.CopyElementArrays(isFirst, groups, member, ranges, copies,
            entry.CopyArrays as HostArrayElementCopy<T>);
        if (start != 0 || copy.Length != held.Length)
        {
            return 0;
        }

        copies.Share(held, copy);
        if (!groups.IsConvertedMember(member))
        {
            return 0;
        }

        entry.Array = copy;
        return owner.PinArray(copy);
    }

    private static bool HasCopy(HostAliasGroups groups, int member) =>
        groups.GroupAt(groups.GetGroup(member)).HostCopy is not null;

    // Gives the elements of a group's new copy copies of the arrays that they hold, once every group has its copy
    // [WHY] An array that the elements hold may be a member of a group itself, whose copy must be in the table first:
    // CopyArrays_ would make another one otherwise
    // [WHY] The arrays of an element under a read-only view of a struct argument are the caller's, whose elements the
    // kernel may write, though the element itself is copied with its group (CopiesElementArraysBack)
    // [WHY] The first member of a group of one element type covers the elements of the others. The members of a group of
    // several element types each copy the arrays of their own elements, and an array or view that two of them reach is
    // copied once (HostArrayCopies.TracksCopies)
    private void CopyElementArrays<T>(bool isFirst, HostAliasGroups groups, int member, ReadOnlySpan<nint> ranges,
        HostArrayCopies copies, HostArrayElementCopy<T>? copyArrays)
    {
        var group = groups.GetGroup(member);
        var isOneType = groups.GroupAt(group).Members is null;
        if (copyArrays is null || (isOneType && !isFirst))
        {
            return;
        }

        if (!isOneType)
        {
            copies.TracksCopies();
        }

        var size = Unsafe.SizeOf<T>();
        var first = isOneType ? 0 : groups.GetOffset(member);
        var length = isOneType
            ? groups.GroupAt(group).Length
            : ranges[(member * HostAliasGroups.RangeFields) + 1];
        (_elementCopies ??= []).Add(() =>
        {
            for (var offset = first; offset < first + length; offset += size)
            {
                if (!CopiesElementArraysBack(groups, group, offset, size))
                {
                    copyArrays(ref HostAliasCopies.GetCopiedElement<T>(groups, group, offset), copies);
                }
            }
        });
    }

    // A view in a group of [In] arguments takes a view over the group's copy; a group with a writer and a writable view
    // in no group keep the original
    private static nint ShareCopyView<T>(HostAliasHeldArrays owner, HostAliasGroups? groups, int member,
        ReadOnlySpan<nint> ranges, HostArrayCopies copies, ref HeldEntry entry)
    {
        if (groups is null || !groups.IsMember(member))
        {
            copies.KeepView<T>(entry.Address, entry.Length);
            return 0;
        }

        var isFirst = !HasCopy(groups, member);
        // [WHY] An ArraySegment<T> or ImmutableArray<T> view takes a view over a T[] copy (HostArrayCopies.CopyView),
        // so it asks for one rather than for the bytes that a Memory<T> view may take
        Memory<T> memory;
        bool found;
        if (entry.RequiresTypedArray)
        {
            found = HostAliasCopies.TryGetHostCopy<T>(groups, member, ranges, out var copy, out var start);
            memory = found ? new Memory<T>(copy, start, (int)(entry.Length / entry.HostSize)) : default;
        }
        else
        {
            found = HostAliasCopies.TryGetHostMemory<T>(groups, member, ranges, out memory);
        }

        if (!found)
        {
            copies.KeepView<T>(entry.Address, entry.Length);
            return 0;
        }

        owner.CopyElementArrays(isFirst, groups, member, ranges, copies,
            entry.CopyArrays as HostArrayElementCopy<T>);
        copies.ShareView(entry.Address, entry.Length, memory);
        if (!groups.IsConvertedMember(member))
        {
            return 0;
        }

        entry.Address = owner.PinView<T>(memory);
        return entry.Address;
    }

    /// <summary>
    /// Pins the arrays added (views were pinned in <see cref="AddView{T}"/>), until <see cref="Free"/>, and reads
    /// their addresses and the traits and names that <see cref="Combine(byte[])"/> and <see cref="Combine(string)"/>
    /// append.
    /// </summary>
    public void Pin()
    {
        _heldRanges = new nint[_entries.Count * HostAliasGroups.RangeFields];
        _heldTraits = new byte[_entries.Count];
        _heldCudaAlignments = new int[_entries.Count];
        var names = new System.Text.StringBuilder();
        for (var i = 0; i < _entries.Count; i++)
        {
            if (i > 0)
            {
                names.Append(',');
            }

            ref readonly var entry = ref CollectionsMarshal.AsSpan(_entries)[i];
            nint address;
            int whole;
            if (entry.Array is { } array)
            {
                names.Append("an array held by a struct argument");
                address = PinArray(array);
                whole = HostAliasGroups.WholeArray;
            }
            else
            {
                names.Append("a view held by a struct argument");
                address = entry.Address;
                whole = 0;
            }

            var at = i * HostAliasGroups.RangeFields;
            _heldRanges[at] = address;
            _heldRanges[at + 1] = entry.IsCompared ? entry.Length : 0;
            _heldRanges[at + 2] = entry.HostSize;
            _heldRanges[at + 3] = entry.DeviceSize;
            _heldRanges[at + 4] = entry.Alignment;
            _heldRanges[at + 5] = entry.Conversion;
            var back = entry.CopiesBack ? HostAliasGroups.CopiesBack : 0;
            // [WHY] Not CopiesBack: an [In] Memory<T> view is not copied back and the kernel still writes it
            var readOnly = entry.ReadOnly ? HostAliasGroups.ReadOnly : 0;
            _heldTraits[i] = (byte)(HostAliasGroups.CopiesIn | back | whole | readOnly);
            // [WHY] A group with converted elements is aligned by its device offsets, not by the host's
            // (HostAliasGrouping.BuildGroup)
            _heldCudaAlignments[i] = entry.Conversion == 0 ? entry.CudaAlignment : -1;
        }

        _heldNames = names.ToString();
    }

    /// <summary>The range list of the arguments followed by one entry per held array or view.</summary>
    /// <param name="ranges">The range list of the arguments, with the arguments still pinned.</param>
    public ReadOnlySpan<nint> Combine(ReadOnlySpan<nint> ranges)
    {
        if (_heldRanges.Length == 0)
        {
            return ranges;
        }

        if (_combined is null || _combined.Length != ranges.Length + _heldRanges.Length)
        {
            _combined = new nint[ranges.Length + _heldRanges.Length];
        }

        ranges.CopyTo(_combined);
        _heldRanges.CopyTo(_combined, ranges.Length);
        return _combined;
    }

    /// <summary>
    /// The traits of the arguments followed by those of the held arrays and views (copied in, copied back when an
    /// argument that holds it does and the view is writable, whole for <c>T[]</c> arrays).
    /// </summary>
    /// <param name="traits">The traits of the arguments.</param>
    public byte[] Combine(byte[] traits)
    {
        if (_heldTraits.Length == 0)
        {
            return traits;
        }

        var combined = new byte[traits.Length + _heldTraits.Length];
        traits.CopyTo(combined, 0);
        _heldTraits.CopyTo(combined, traits.Length);
        return combined;
    }

    /// <summary>
    /// The names of the arguments followed by a name for each held array or view, for the exception messages.
    /// </summary>
    /// <param name="names">The names of the arguments, separated by commas (empty when there are none).</param>
    public string Combine(string names)
    {
        if (_heldNames.Length == 0)
        {
            return names;
        }

        return names.Length == 0 ? _heldNames : $"{names},{_heldNames}";
    }

    /// <summary>
    /// The CUDA alignments of the arguments followed by those of the held arrays and views, for
    /// <see cref="HostAliasGroups.ThrowIfNoDeviceAlignment"/>: a CPU launcher holds them at the CPU alignment, and an
    /// overlap that CUDA cannot align throws on the CPU paths as well.
    /// </summary>
    /// <param name="deviceAlignments">The CUDA alignments of the arguments.</param>
    public ReadOnlySpan<int> CombineDeviceAlignments(ReadOnlySpan<int> deviceAlignments)
    {
        if (_heldCudaAlignments.Length == 0)
        {
            return deviceAlignments;
        }

        var combined = new int[deviceAlignments.Length + _heldCudaAlignments.Length];
        deviceAlignments.CopyTo(combined);
        _heldCudaAlignments.CopyTo(combined, deviceAlignments.Length);
        return combined;
    }

    /// <summary>
    /// CUDA: records the region of each held array or view that is a member of a group in <paramref name="regions"/>,
    /// so that the <c>Marshal_</c> of its struct takes the group's region instead of allocating another one.
    /// </summary>
    /// <param name="groups">The groups of the launch, after <see cref="HostAliasGroups.CopyToDevice"/>.</param>
    /// <param name="first">The number of arguments, which is the member number of the first held entry.</param>
    /// <param name="regions">The launch's table of device regions.</param>
    public void AddRegions(HostAliasGroups groups, int first, DeviceArrayRegions? regions)
    {
        if (regions is null)
        {
            return;
        }

        for (var i = 0; i < _entries.Count; i++)
        {
            if (groups.IsMember(first + i))
            {
                var region = groups.GetDevicePointer(first + i);
                ref readonly var entry = ref CollectionsMarshal.AsSpan(_entries)[i];
                if (entry.Array is { } array)
                {
                    regions.AddShared(array, region);
                }
                else
                {
                    regions.AddSharedView(entry.Address, entry.Length, region);
                }
            }
        }
    }

    /// <summary>
    /// CPU: records the buffer (<see cref="HostAliasStaging"/>) of each held array or view that is a member of a group of
    /// converted elements in <paramref name="arrays"/>, so that the <c>Marshal_</c> of its struct takes the group's
    /// buffer instead of converting the elements into a shadow of its own. The CPU counterpart of
    /// <see cref="AddRegions"/>; a group of elements that are read as they are needs none, as every member is the
    /// caller's memory.
    /// </summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="first">The number of arguments, which is the member number of the first held entry.</param>
    /// <param name="arrays">The launch's table of arrays.</param>
    public void AddStagedRegions(HostAliasGroups groups, int first, HostArrayRegions arrays)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            var member = first + i;
            if (!groups.IsConvertedMember(member))
            {
                continue;
            }

            var buffer = HostAliasStaging.GetBufferPointer(groups, member);
            ref readonly var entry = ref CollectionsMarshal.AsSpan(_entries)[i];
            if (entry.Array is { } array)
            {
                arrays.RecordShared(array, buffer);
            }
            else
            {
                arrays.AddSharedView(entry.Address, entry.Length, buffer);
            }
        }
    }

    /// <summary>
    /// Whether the kernel's writes into the arrays that the elements of a held view hold go back to the caller, though its
    /// group itself does not: a read-only view (<c>ReadOnlyMemory&lt;T&gt;</c>, <c>ImmutableArray&lt;T&gt;</c>) of
    /// elements of conversion <paramref name="key"/> that a copied-back argument holds.
    /// </summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="first">The number of arguments, which is the member number of the first held entry.</param>
    /// <param name="entry">The held array or view, counted from the first.</param>
    /// <param name="key">The launcher's number of the element type.</param>
    public bool ReturnsElementArrays(HostAliasGroups groups, int first, int entry, int key)
    {
        ref readonly var held = ref CollectionsMarshal.AsSpan(_entries)[entry];
        return held.ElementArraysCopyBack && held.Conversion == key && groups.KeepsHostElements(first + entry);
    }

    // Whether a held view that returns the arrays of its elements covers one of the <size> bytes at <offset> of a group
    private bool CopiesElementArraysBack(HostAliasGroups groups, int group, nint offset, nint size)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            ref readonly var entry = ref CollectionsMarshal.AsSpan(_entries)[i];
            if (entry.ElementArraysCopyBack && groups.GetGroup(_firstMember + i) == group &&
                groups.GetOffset(_firstMember + i) is var start && offset < start + entry.Length &&
                start < offset + size)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// CPU: gives each held array or view that is a member of a group of [In] arguments the copy of its group in
    /// <paramref name="copies"/>, so that the copies of the struct arguments that hold it take it. One that a writable
    /// argument holds and that is in no group is kept: no copy of an element that holds it as well replaces it. So is a
    /// read-only view that such an argument holds, whose elements may hold the caller's arrays.
    /// </summary>
    /// <param name="groups">The groups of the launch, or <see langword="null"/> when no arguments overlap.</param>
    /// <param name="first">The number of arguments, which is the member number of the first held entry.</param>
    /// <param name="ranges">The combined range list, pinned.</param>
    /// <param name="copies">The launch's table of copies.</param>
    public void ShareCopies(HostAliasGroups? groups, int first, ReadOnlySpan<nint> ranges, HostArrayCopies copies)
    {
        // T[] arrays and typed-array views (ArraySegment, ImmutableArray) establish the group's CLR array copy before
        // Memory/ReadOnlyMemory views attach to it, matching AliasGroupEmitter.WriteCpuTypedCopiesFirst
        _firstMember = first;
        ShareCopiesPass(groups, first, ranges, copies, ShareEntryKind.WholeArray);
        ShareCopiesPass(groups, first, ranges, copies, ShareEntryKind.TypedArrayView);
        ShareCopiesPass(groups, first, ranges, copies, ShareEntryKind.MemoryView);
        if (_elementCopies is not null)
        {
            foreach (var copyElements in _elementCopies)
            {
                copyElements();
            }

            _elementCopies = null;
        }
    }

    private void ShareCopiesPass(HostAliasGroups? groups, int first, ReadOnlySpan<nint> ranges,
        HostArrayCopies copies, ShareEntryKind kind)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            ref var entry = ref CollectionsMarshal.AsSpan(_entries)[i];
            // [WHY] The arrays of an in struct are the caller's, whose elements the kernel may write, though the element
            // that the in argument refers to is copied with its group
            if (groups?.IsMember(first + i) != true && !entry.CopiesBack && !entry.ElementArraysCopyBack)
            {
                continue;
            }

            var entryKind = entry.Array is not null
                ? ShareEntryKind.WholeArray
                : entry.RequiresTypedArray
                    ? ShareEntryKind.TypedArrayView
                    : ShareEntryKind.MemoryView;
            if (entryKind == kind)
            {
                var address = entry.Sharer(this, groups, first + i, ranges, copies, ref entry);
                if (address != 0)
                {
                    // [WHY] The conversion of the group starts from the copy, not from the caller's elements, which hold
                    // the arrays that the kernel must not write
                    _heldRanges[i * HostAliasGroups.RangeFields] = address;
                }
            }
        }
    }

    // A launch that failed before Free leaves its pins to the finalizer
    ~HostAliasHeldArrays() => Free();

    /// <summary>Unpins the arrays and views and forgets them.</summary>
    public void Free()
    {
        GC.SuppressFinalize(this);
        foreach (var pin in _pins)
        {
            pin.Dispose();
        }

        ExceptionDispatchInfo? error = null;
        HostArrayViews.Release(_viewPins, ref error);
        if (_viewHolders is not null)
        {
            HostArrayViews.Release(_viewHolders, ref error);
            _viewHolders = null;
        }

        _pins.Clear();
        _viewPins.Clear();
        _entries.Clear();
        _mappedConversions?.Clear();
        _elementCopies = null;
        _heldRanges = [];
        _heldTraits = [];
        _heldCudaAlignments = [];
        _heldNames = "";
        _combined = null;
        error?.Throw();
    }
}
