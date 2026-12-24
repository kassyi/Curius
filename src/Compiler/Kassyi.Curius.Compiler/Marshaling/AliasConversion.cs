namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// A converted element type among the arguments that a launcher compares for overlaps (<see cref="LaunchAliasPlan"/>):
/// a group of such arguments is converted as a whole, element by element, into one buffer in the device layout
/// (<c>HostAliasStaging</c> of the runtime), with the element's generated <c>Marshal_</c> and <c>Unmarshal_</c>.
/// </summary>
/// <param name="Key">
/// The number that the ranges of the element type carry (<see cref="AliasRange.ConversionKey"/>).
/// </param>
/// <param name="HostType">The host element type.</param>
/// <param name="ShadowType">The <c>AotContexts</c> shadow struct of the element, its device layout.</param>
/// <param name="MarshalMethod">The <c>Marshal_</c> method of the element.</param>
/// <param name="UnmarshalMethod">The <c>Unmarshal_</c> method of the element.</param>
/// <param name="Allocations">
/// What <c>Marshal_</c> records its allocations in: the CUDA launch's <c>DeviceArrayRegions</c> (or <c>null</c>), or
/// the CPU launch's list of pinned handles.
/// </param>
/// <param name="HeldArraysMethod">
/// The <c>UnmarshalArrays_</c> method of an element that holds arrays, when a struct argument holds a read-only view of
/// such elements, otherwise <see langword="null"/>: the view cannot change them, but the arrays that they hold are the
/// caller's.
/// </param>
/// <remarks>
/// A group of several element types is converted in one run per type and range (<c>HostAliasPlacement</c> of the runtime),
/// for which the launcher passes the fields of each type (<see cref="LayoutMethod"/>).
/// </remarks>
internal readonly record struct AliasConversion(
    int Key,
    string HostType,
    string ShadowType,
    string MarshalMethod,
    string UnmarshalMethod,
    string Allocations,
    string? HeldArraysMethod = null)
{
    /// <summary>The <c>AliasLayout_</c> method of the element (<see cref="StructLayoutMethodEmitter"/>).</summary>
    public string LayoutMethod => AotHostNames.GetAliasLayoutMethodName(MarshalMethod);
}
