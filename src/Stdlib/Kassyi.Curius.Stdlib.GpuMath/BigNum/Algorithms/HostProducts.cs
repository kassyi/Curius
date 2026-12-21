namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Products of unsigned integers (little-endian 64-bit words) for the host subtree of the divstep gcd: the low
/// <c>r.Length</c> words of <c>a * b</c>, from one of three routes that return the same words. The route is chosen once
/// per process from the CPU and the native library (<see cref="HostProductRouteSelector"/>).
/// </summary>
/// <remarks>
/// A product needs scratch memory: <see cref="ScratchWords"/> words, owned by the caller so that the hot path allocates
/// nothing. <c>r</c> must overlap neither operand nor the scratch, and the scratch must overlap neither operand: a
/// route writes the scratch before it has read all of an operand.
/// </remarks>
internal static unsafe class HostProducts
{
    // A word count above this makes 64 * words overflow int
    private const int MaxWords = 1 << 24;

    private static readonly Lazy<State> s_state = new(CreateState);

    /// <summary>
    /// Gets the route that <see cref="HostProductRoute.Auto"/> resolves to.
    /// </summary>
    /// <exception cref="InvalidOperationException">The signature of the native library is bad.</exception>
    public static HostProductRoute Available => s_state.Value.Route;

    /// <summary>Gets what the loader found for the native library.</summary>
    public static HostLibraryLoad LibraryLoad => s_state.Value.Library.Load;

    /// <summary>Gets the CPU features this process was judged by.</summary>
    public static HostCpuRecord Cpu => s_state.Value.Cpu;

    /// <summary>
    /// Returns whether <paramref name="route"/> can run here. <see cref="HostProductRoute.Auto"/> and
    /// <see cref="HostProductRoute.Scalar"/> always can.
    /// </summary>
    public static bool IsSupported(HostProductRoute route)
    {
        var state = s_state.Value;
        return route switch
        {
            HostProductRoute.Auto or HostProductRoute.Scalar => true,
            HostProductRoute.Ifma => HostProductRouteSelector.IsIfmaUsable(state.Cpu, state.Library.Load),
            HostProductRoute.DoubleFma => state.Cpu.Avx512F,
            _ => false
        };
    }

    /// <summary>
    /// Returns the scratch words a product of <paramref name="an"/> and <paramref name="bn"/> words needs, for any
    /// result length and any route.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A count is negative or above 2^24.</exception>
    public static int ScratchWords(int an, int bn)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(an);
        ArgumentOutOfRangeException.ThrowIfNegative(bn);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(an, MaxWords);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bn, MaxWords);
        if (an == 0 || bn == 0)
        {
            return 0;
        }

        var ma = LimbCount(an);
        var mb = LimbCount(bn);
        return checked((int)(ma + SidePadding + mb + SidePadding + (2 * RoundUpToBlock(ma + mb))));
    }

    /// <summary>
    /// Writes the low <c>r.Length</c> words of <c>a * b</c> to <paramref name="r"/>, zero above the product (when
    /// <c>r.Length</c> exceeds <c>a.Length + b.Length</c>).
    /// </summary>
    /// <param name="r">The result.</param>
    /// <param name="a">The first factor; leading zero words are allowed.</param>
    /// <param name="b">The second factor.</param>
    /// <param name="scratch">At least <see cref="ScratchWords"/> words; its content is unspecified afterwards.</param>
    /// <param name="route">The route; <see cref="HostProductRoute.Auto"/> takes <see cref="Available"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="r"/> overlaps <paramref name="a"/>, <paramref name="b"/> or
    /// <paramref name="scratch"/>, <paramref name="scratch"/> overlaps <paramref name="a"/> or <paramref name="b"/>,
    /// or the scratch is too short.</exception>
    /// <exception cref="PlatformNotSupportedException">This machine does not have <paramref name="route"/>.</exception>
    public static void Multiply(
        Span<ulong> r,
        ReadOnlySpan<ulong> a,
        ReadOnlySpan<ulong> b,
        Span<ulong> scratch,
        HostProductRoute route)
    {
        if (r.Overlaps(a) || r.Overlaps(b) || r.Overlaps(scratch))
        {
            throw new ArgumentException("The result of a product must not overlap a factor or the scratch.", nameof(r));
        }

        if (scratch.Overlaps(a) || scratch.Overlaps(b))
        {
            throw new ArgumentException("The scratch of a product must not overlap a factor.", nameof(scratch));
        }

        if (scratch.Length < ScratchWords(a.Length, b.Length))
        {
            throw new ArgumentException("The scratch is shorter than ScratchWords.", nameof(scratch));
        }

        fixed (ulong* pr = r, pa = a, pb = b, ps = scratch)
        {
            Multiply(pr, r.Length, pa, a.Length, pb, b.Length, ps, route);
        }
    }

    /// <summary>
    /// The pointer form of <see cref="Multiply(Span{ulong}, ReadOnlySpan{ulong}, ReadOnlySpan{ulong}, Span{ulong},
    /// HostProductRoute)"/> for the hot path: it checks nothing but the route. The caller guarantees the lengths, the
    /// scratch, that the result overlaps nothing and that the scratch overlaps no factor.
    /// </summary>
    public static void Multiply(
        ulong* r,
        int rn,
        ulong* a,
        int an,
        ulong* b,
        int bn,
        ulong* scratch,
        HostProductRoute route)
    {
        var state = s_state.Value;
        switch (route == HostProductRoute.Auto ? state.Route : route)
        {
            case HostProductRoute.Ifma when HostProductRouteSelector.IsIfmaUsable(state.Cpu, state.Library.Load):
                state.Library.Multiply(r, rn, a, an, b, bn, scratch);
                break;
            case HostProductRoute.DoubleFma when state.Cpu.Avx512F:
                HostProductsDoubleFma.Multiply(r, rn, a, an, b, bn, scratch);
                break;
            case HostProductRoute.Scalar:
                HostProductsScalar.Multiply(r, rn, a, an, b, bn);
                break;
            default:
                throw new PlatformNotSupportedException($"The product route {route} is not available on this machine.");
        }
    }

    /// <summary>The 52-bit limbs of a number of <paramref name="words"/> 64-bit words.</summary>
    internal static long LimbCount(int words) => (((long)words * 64) + 51) / 52;

    /// <summary>The zero limbs on each side of the second factor, which let a block read past either end.</summary>
    internal const int SidePadding = 32;

    /// <summary>The columns of a block, rounded up.</summary>
    internal static long RoundUpToBlock(long columns) => (columns + 31) & ~31L;

    private static State CreateState()
    {
        var cpu = HostCpuRecord.Read();
        var library = HostProductLibrary.TryLoad(HostProductLibrary.DefaultPath);
        return new State(cpu, library, HostProductRouteSelector.Select(cpu, library.Load));
    }

    private sealed record State(HostCpuRecord Cpu, HostProductLibrary Library, HostProductRoute Route);
}
