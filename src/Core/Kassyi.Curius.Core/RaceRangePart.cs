namespace Kassyi.Curius.Core;

/// <summary>One range as it was registered, before overlapping ranges are merged.</summary>
internal readonly record struct RaceRangePart(nint Start, nint End, int Granule, string Name, RaceRangeKind Kind);
