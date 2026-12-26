using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// The conversion of a group of overlapping arguments whose elements the launcher converts between the host and the
/// device layout (<see cref="HostAliasGroupLayout.ConversionKey"/>): the elements of the whole group on the host, and
/// one pinned buffer of them in the device layout, which the launcher fills element by element with the generated
/// <c>Marshal_</c> methods and reads back with <c>Unmarshal_</c>. The CPU kernel reads the buffer in place; the CUDA
/// launcher copies it to and from the group's region.
/// </summary>
/// <remarks>
/// The members address the buffer at their device offsets (<see cref="HostAliasGroups.Find(ReadOnlySpan{nint}, ReadOnlySpan{byte}, string, HostAliasLayoutSource)"/>
/// checks that they can), so a write through one member is seen through the others, as in C#. A group whose members have
/// different element types is converted in several runs (<see cref="HostAliasGroups.GetConversion"/>), and the members
/// that the device reads as they are are copied by their bytes after the runs.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class HostAliasStaging
{
    // The alignment that the buffer gives its first element: the widest device element alignment
    private const int BufferAlignment = 16;

    /// <summary>The host elements of run <paramref name="conversion"/>.</summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="conversion">The number of the run (<see cref="HostAliasGroups.GetConversion"/>).</param>
    /// <param name="ranges">The range list of the launch, with the arguments pinned.</param>
    /// <typeparam name="T">The host element type of the run.</typeparam>
    public static Span<T> GetHostElements<T>(HostAliasGroups groups, int conversion, ReadOnlySpan<nint> ranges)
    {
        var run = groups.GetConversion(conversion);
        return GetHostSpan<T>(ranges, run.Member, run.Count);
    }

    /// <summary>
    /// The elements of run <paramref name="conversion"/> in the device layout, in the group's pinned buffer, which is made
    /// on the first call and kept until the launch ends.
    /// </summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="conversion">The number of the run.</param>
    /// <typeparam name="TShadow">The device layout of the element (the native shadow struct).</typeparam>
    public static Span<TShadow> GetBuffer<TShadow>(HostAliasGroups groups, int conversion)
    {
        var run = groups.GetConversion(conversion);
        return GetBufferSpan<TShadow>(groups, run.Member, run.Count);
    }

    /// <summary>The host elements of member <paramref name="index"/>.</summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="index">The member.</param>
    /// <param name="ranges">The range list of the launch, with the arguments pinned.</param>
    /// <typeparam name="T">The host element type of the member.</typeparam>
    public static Span<T> GetMemberElements<T>(HostAliasGroups groups, int index, ReadOnlySpan<nint> ranges) =>
        GetHostSpan<T>(ranges, index, GetMemberCount<T>(ranges, index));

    /// <summary>The elements of member <paramref name="index"/> in the group's buffer.</summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="index">The member.</param>
    /// <param name="ranges">The range list of the launch.</param>
    /// <typeparam name="T">The host element type of the member.</typeparam>
    /// <typeparam name="TShadow">The device layout of the element.</typeparam>
    public static Span<TShadow> GetMemberBuffer<T, TShadow>(HostAliasGroups groups, int index,
        ReadOnlySpan<nint> ranges) =>
        GetBufferSpan<TShadow>(groups, index, GetMemberCount<T>(ranges, index));

    private static int GetMemberCount<T>(ReadOnlySpan<nint> ranges, int index) =>
        checked((int)(ranges[(index * HostAliasGroups.RangeFields) + 1] / Unsafe.SizeOf<T>()));

    private static unsafe Span<T> GetHostSpan<T>(ReadOnlySpan<nint> ranges, int index, int count) =>
        MemoryMarshal.CreateSpan(ref Unsafe.AsRef<T>((void*)ranges[index * HostAliasGroups.RangeFields]), count);

    private static unsafe Span<TShadow> GetBufferSpan<TShadow>(HostAliasGroups groups, int index, int count) =>
        MemoryMarshal.CreateSpan(ref Unsafe.AsRef<TShadow>((void*)GetBufferPointer(groups, index)), count);

    /// <summary>
    /// CPU: the address in the buffer of member <paramref name="index"/>, which the native kernel takes instead of a
    /// shadow of the member's own.
    /// </summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="index">The member.</param>
    public static unsafe IntPtr GetBufferPointer(HostAliasGroups groups, int index)
    {
        ref var state = ref groups.GroupAt(groups.GetGroup(index));
        var buffer = state.Staging ?? CreateBuffer(ref state);
        var start = (IntPtr)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(buffer));
        return start + state.StagingStart + groups.GetDeviceOffset(index);
    }

    /// <summary>
    /// CUDA: copies the buffers of the converted groups that any member copies in to their regions, after the launcher
    /// converted their elements, and waits.
    /// </summary>
    /// <param name="groups">The groups of the launch, after <see cref="HostAliasGroups.CopyToDevice"/>.</param>
    /// <param name="ranges">The range list of the launch, with the arguments pinned.</param>
    /// <param name="stream">The stream of the launch.</param>
    public static void CopyToDevice(HostAliasGroups groups, ReadOnlySpan<nint> ranges, IntPtr stream)
    {
        CopyBytesIn(groups, ranges);
        var copied = false;
        for (var g = 0; g < groups.GroupCount; g++)
        {
            ref var state = ref groups.GroupAt(g);
            if (state.CopiesIn && state.ConversionKey != 0)
            {
                CudaException.ThrowIfError(CudaDriverApi.cuMemcpyHtoDAsync_v2(
                    state.Base, GetBufferStart(ref state), state.DeviceLength, stream));
                copied = true;
            }
        }

        if (copied)
        {
            CudaException.ThrowIfError(RelaxedDriverCalls.StreamSynchronize(stream));
        }
    }

    /// <summary>
    /// CUDA: copies the regions of the converted groups into their buffers and waits, before the launcher converts their
    /// elements back.
    /// </summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="stream">The stream of the launch.</param>
    public static void CopyToHost(HostAliasGroups groups, IntPtr stream)
    {
        var copied = false;
        for (var g = 0; g < groups.GroupCount; g++)
        {
            ref var state = ref groups.GroupAt(g);
            if (state.CopiesBack && state.ConversionKey != 0)
            {
                CudaException.ThrowIfError(CudaDriverApi.cuMemcpyDtoHAsync_v2(
                    GetBufferStart(ref state), state.Base, state.DeviceLength, stream));
                copied = true;
            }
        }

        if (copied)
        {
            CudaException.ThrowIfError(RelaxedDriverCalls.StreamSynchronize(stream));
        }
    }

    /// <summary>
    /// Copies the members that the device reads as they are into the buffers of their converted groups, after the
    /// launcher converted the elements of the other members.
    /// </summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="ranges">The range list of the launch, with the arguments pinned.</param>
    /// <remarks>
    /// Converting an element clears the padding that such a member may cover, so the bytes come after the elements.
    /// </remarks>
    public static void CopyBytesIn(HostAliasGroups groups, ReadOnlySpan<nint> ranges) =>
        CopyBytes(groups, ranges, isBack: false);

    /// <summary>
    /// Copies the members that the device reads as they are back from the buffers of their converted groups, after the
    /// launcher converted the elements of the other members back.
    /// </summary>
    /// <param name="groups">The groups of the launch.</param>
    /// <param name="ranges">The range list of the launch, with the arguments pinned.</param>
    public static void CopyBytesBack(HostAliasGroups groups, ReadOnlySpan<nint> ranges) =>
        CopyBytes(groups, ranges, isBack: true);

    private static unsafe void CopyBytes(HostAliasGroups groups, ReadOnlySpan<nint> ranges, bool isBack)
    {
        for (var g = 0; g < groups.GroupCount; g++)
        {
            ref var state = ref groups.GroupAt(g);
            if (state.Members is not { } members || !(isBack ? state.CopiesBack : state.CopiesIn))
            {
                continue;
            }

            foreach (var member in members)
            {
                if (member.Layout is null)
                {
                    var host = (void*)ranges[member.Index * HostAliasGroups.RangeFields];
                    var buffer = (void*)(GetBufferStart(ref state) + member.Device);
                    var (from, to) = isBack ? ((nint)buffer, (nint)host) : ((nint)host, (nint)buffer);
                    Buffer.MemoryCopy((void*)from, (void*)to, member.HostLength, member.HostLength);
                }
            }
        }
    }

    private static unsafe IntPtr GetBufferStart(ref HostAliasGroup state)
    {
        var buffer = state.Staging ?? CreateBuffer(ref state);
        return (IntPtr)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(buffer)) + state.StagingStart;
    }

    // A pinned buffer whose group starts past an address aligned to BufferAlignment by the group's shift, so that every
    // member is aligned for its elements, as in the device region
    private static unsafe byte[] CreateBuffer(ref HostAliasGroup state)
    {
        var length = checked((int)state.DeviceLength);
        var buffer = GC.AllocateArray<byte>(length + (2 * BufferAlignment), pinned: true);
        var address = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(buffer));
        var aligned = (address + (BufferAlignment - 1)) & ~(nint)(BufferAlignment - 1);
        state.Staging = buffer;
        state.StagingStart = checked((int)(aligned - address + state.Shift));
        return buffer;
    }
}
