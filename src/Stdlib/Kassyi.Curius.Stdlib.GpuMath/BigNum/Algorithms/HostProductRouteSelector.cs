namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>Chooses the product route from the CPU and the load result of the native library.</summary>
internal static class HostProductRouteSelector
{
    /// <summary>
    /// Returns the best route: <see cref="HostProductRoute.Ifma"/> when the library loaded with the expected ABI
    /// version and the CPU has AVX-512 F, VL and IFMA; else <see cref="HostProductRoute.DoubleFma"/> with AVX-512 F;
    /// else <see cref="HostProductRoute.Scalar"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The signature of the library is bad: the installation is corrupt,
    /// and no route is chosen, as for a kernel module.</exception>
    public static HostProductRoute Select(HostCpuRecord cpu, HostLibraryLoad load)
    {
        if (load.Status == HostLibraryStatus.BadSignature)
        {
            throw new InvalidOperationException(
                "The signature of the native product library does not match a trusted key; reinstall the package.");
        }

        if (IsIfmaUsable(cpu, load))
        {
            return HostProductRoute.Ifma;
        }

        return cpu.Avx512F ? HostProductRoute.DoubleFma : HostProductRoute.Scalar;
    }

    /// <summary>Returns whether <see cref="HostProductRoute.Ifma"/> can run: the library and every CPU feature it
    /// needs.</summary>
    public static bool IsIfmaUsable(HostCpuRecord cpu, HostLibraryLoad load) =>
        load.Status == HostLibraryStatus.Loaded &&
        load.AbiVersion == HostProductLibrary.ExpectedAbiVersion &&
        cpu.Avx512F && cpu.Avx512Vl && cpu.Avx512Ifma;
}
