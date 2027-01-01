namespace Kassyi.Curius.Core;

/// <summary>Finds the place of a site of the race detector by its number.</summary>
/// <param name="site">The site number.</param>
/// <param name="place">The registered site.</param>
/// <returns>Whether the site is registered.</returns>
internal delegate bool RaceSiteResolver(int site, out ManagedRaceSite place);
