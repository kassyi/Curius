using System.ComponentModel;

namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// Describes to <see cref="HostAliasGroups.Find(ReadOnlySpan{nint}, ReadOnlySpan{byte}, string, HostAliasLayoutSource)"/>
/// the converted element type that carries the number <paramref name="key"/>.
/// </summary>
/// <param name="key">The launcher's number of the element type.</param>
/// <param name="layout">
/// The layout to fill: <see cref="HostAliasLayout.Of{T, TShadow}"/> and the generated <c>AliasLayout_</c> of the type.
/// A number that the launcher does not know leaves it empty.
/// </param>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate void HostAliasLayoutSource(int key, HostAliasLayout layout);
