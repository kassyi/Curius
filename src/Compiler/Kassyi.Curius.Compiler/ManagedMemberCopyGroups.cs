using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler;

/// <summary>The export of a struct that no device code of its assembly needs to use (<c>GpuKernelGenerator</c>).</summary>
/// <param name="Records">The records of the struct and of the structs that its text names.</param>
/// <param name="MemberCopies">The managed copies of the members that C# itself runs.</param>
internal readonly record struct StandaloneStructExport(
    EquatableArray<DeviceExportRecord> Records,
    EquatableArray<ManagedMemberCopy> MemberCopies)
{
    /// <summary>Whether the struct is not exported.</summary>
    public bool IsEmpty => Records.IsDefaultOrEmpty && MemberCopies.IsDefaultOrEmpty;
}

/// <summary>The managed copies of the members of one struct (<see cref="ManagedMemberCopy"/>), written into one file.</summary>
internal readonly record struct ManagedMemberCopyGroup(HostClassHeader Class, EquatableArray<string> Sources);

/// <summary>Gathers the member copies that the kernels, the device functions and the exported structs of a project need.</summary>
internal static class ManagedMemberCopyGroups
{
    /// <summary>One group per struct, in the order of the first use; each member once, whoever reaches it.</summary>
    public static ImmutableArray<ManagedMemberCopyGroup> Create(ImmutableArray<TranspiledKernelResult> kernels,
        ImmutableArray<TranspiledDeviceMethodResult> devices, ImmutableArray<StandaloneStructExport> structs)
    {
        var gathered = new Gathered();
        foreach (var kernel in kernels)
        {
            gathered.Add(kernel.MemberCopies);
        }

        foreach (var device in devices)
        {
            gathered.Add(device.MemberCopies);
        }

        foreach (var export in structs)
        {
            gathered.Add(export.MemberCopies);
        }

        return gathered.ToGroups();
    }

    private sealed class Gathered
    {
        private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
        private readonly ImmutableArray<HostClassHeader>.Builder _classes =
            ImmutableArray.CreateBuilder<HostClassHeader>();
        private readonly Dictionary<string, ImmutableArray<string>.Builder> _sources = new(StringComparer.Ordinal);

        public void Add(EquatableArray<ManagedMemberCopy> copies)
        {
            if (copies.IsDefaultOrEmpty)
            {
                return;
            }

            foreach (var copy in copies)
            {
                if (!_ids.Add(copy.Id))
                {
                    continue;
                }

                if (!_sources.TryGetValue(copy.Class.HintName, out var sources))
                {
                    sources = ImmutableArray.CreateBuilder<string>();
                    _sources.Add(copy.Class.HintName, sources);
                    _classes.Add(copy.Class);
                }

                sources.Add(copy.Source);
            }
        }

        public ImmutableArray<ManagedMemberCopyGroup> ToGroups()
        {
            var groups = ImmutableArray.CreateBuilder<ManagedMemberCopyGroup>(_classes.Count);
            foreach (var header in _classes)
            {
                groups.Add(new ManagedMemberCopyGroup(header,
                    _sources[header.HintName].ToImmutable().AsEquatableArray()));
            }

            return groups.MoveToImmutable();
        }
    }
}
