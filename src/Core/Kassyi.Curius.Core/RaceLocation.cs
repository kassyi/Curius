namespace Kassyi.Curius.Core;

/// <summary>The element that an access is to, for the text of a report.</summary>
/// <param name="Range">The range that holds the element.</param>
/// <param name="Element">The index of the element in the range.</param>
/// <param name="Address">The address of the first byte of the element.</param>
internal readonly record struct RaceLocation(RaceRange Range, long Element, nint Address);
