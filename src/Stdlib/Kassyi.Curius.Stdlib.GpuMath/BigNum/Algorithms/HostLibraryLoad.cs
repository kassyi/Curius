namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>What the loader found when it looked for the native product library.</summary>
internal enum HostLibraryStatus
{
    /// <summary>There is no library file, or this process is not x64.</summary>
    Missing,

    /// <summary>The file exists and is signed, but the operating system did not load it.</summary>
    LoadFailed,

    /// <summary>The signature of the file does not match a trusted key: the installation is corrupt.</summary>
    BadSignature,

    /// <summary>The library is loaded and reports an ABI version.</summary>
    Loaded
}

/// <summary>The result of looking for the native product library, as plain data for the route selector.</summary>
/// <param name="Status">What the loader found.</param>
/// <param name="AbiVersion">The ABI version the library reports; 0 unless <paramref name="Status"/> is
/// <see cref="HostLibraryStatus.Loaded"/>.</param>
internal readonly record struct HostLibraryLoad(HostLibraryStatus Status, int AbiVersion);
