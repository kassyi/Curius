using Kassyi.Curius.Runtime.Aot;

namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The native product library (<c>HostProducts_x64.dll</c>, built from <c>native/HostProducts.cpp</c> beside the
/// assembly): loaded after its signature is verified, as a CPU kernel module is. The library loads on every x86-64 CPU;
/// whether its product function may run is the route selector's decision.
/// </summary>
internal sealed unsafe class HostProductLibrary
{
    /// <summary>The ABI version this code speaks; a library of another version is not used.</summary>
    public const int ExpectedAbiVersion = 1;

    /// <summary>The file name of the library on every operating system.</summary>
    public const string FileName = "HostProducts_x64.dll";

    private readonly delegate* unmanaged[Cdecl]<ulong*, int, ulong*, int, ulong*, int, ulong*, void> _multiply;
    private readonly delegate* unmanaged[Cdecl]<int, int, int> _scratchWords;

    private HostProductLibrary(
        HostLibraryLoad load,
        delegate* unmanaged[Cdecl]<ulong*, int, ulong*, int, ulong*, int, ulong*, void> multiply,
        delegate* unmanaged[Cdecl]<int, int, int> scratchWords)
    {
        Load = load;
        _multiply = multiply;
        _scratchWords = scratchWords;
    }

    /// <summary>Gets what the loader found.</summary>
    public HostLibraryLoad Load { get; }

    /// <summary>Gets the path where the library is expected: beside the assembly.</summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>
    /// Looks for the library at <paramref name="path"/>, verifies its signature and loads it. Never throws for a
    /// missing, unloadable or badly signed library: <see cref="Load"/> says which.
    /// </summary>
    public static HostProductLibrary TryLoad(string path)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 || !File.Exists(path))
        {
            return Failed(HostLibraryStatus.Missing);
        }

        byte[] image;
        try
        {
            image = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The file went away after the check, or another process holds it: the C# routes run. A throw here would
            // be cached with the state of the routes for the life of the process
            return Failed(exception is FileNotFoundException ? HostLibraryStatus.Missing : HostLibraryStatus.LoadFailed);
        }

        try
        {
            _ = AotSignatureValidator.ExtractAndVerify(image);
        }
        catch (InvalidOperationException)
        {
            // The validator reports a signature that matches no trusted key (or a file too short to hold one) this way
            return Failed(HostLibraryStatus.BadSignature);
        }

        if (!NativeLibrary.TryLoad(Path.GetFullPath(path), out var handle))
        {
            return Failed(HostLibraryStatus.LoadFailed);
        }

        if (!NativeLibrary.TryGetExport(handle, "curius_host_abi_version", out var abiExport) ||
            !NativeLibrary.TryGetExport(handle, "curius_host_mul", out var multiplyExport) ||
            !NativeLibrary.TryGetExport(handle, "curius_host_mul_scratch", out var scratchExport))
        {
            NativeLibrary.Free(handle);
            return Failed(HostLibraryStatus.LoadFailed);
        }

        var abi = ((delegate* unmanaged[Cdecl]<int>)abiExport)();
        if (abi != ExpectedAbiVersion)
        {
            // Another version is not called; the selector sees its number
            NativeLibrary.Free(handle);
            return new HostProductLibrary(new HostLibraryLoad(HostLibraryStatus.Loaded, abi), null, null);
        }

        return new HostProductLibrary(
            new HostLibraryLoad(HostLibraryStatus.Loaded, abi),
            (delegate* unmanaged[Cdecl]<ulong*, int, ulong*, int, ulong*, int, ulong*, void>)multiplyExport,
            (delegate* unmanaged[Cdecl]<int, int, int>)scratchExport);
    }

    /// <summary>
    /// Writes the low <paramref name="rn"/> words of <c>a * b</c> to <paramref name="r"/>, zero above the product.
    /// Needs the IFMA features of the CPU, which the caller checked.
    /// </summary>
    public void Multiply(ulong* r, int rn, ulong* a, int an, ulong* b, int bn, ulong* scratch)
    {
        if (_multiply is null)
        {
            throw new InvalidOperationException("The native product library has the wrong ABI version.");
        }

        _multiply(r, rn, a, an, b, bn, scratch);
    }

    /// <summary>Returns the scratch words the library needs for an <paramref name="an"/> x <paramref name="bn"/>
    /// product.</summary>
    public int ScratchWords(int an, int bn) =>
        _scratchWords is null
            ? throw new InvalidOperationException("The native product library has the wrong ABI version.")
            : _scratchWords(an, bn);

    private static HostProductLibrary Failed(HostLibraryStatus status) =>
        new(new HostLibraryLoad(status, 0), null, null);
}
