namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>The result of looking for the native product library, as plain data for the route selector.</summary>
/// <param name="Status">What the loader found.</param>
/// <param name="AbiVersion">The ABI version the library reports; 0 unless <paramref name="Status"/> is
/// <see cref="HostLibraryStatus.Loaded"/>.</param>
internal readonly record struct HostLibraryLoad(HostLibraryStatus Status, int AbiVersion);
