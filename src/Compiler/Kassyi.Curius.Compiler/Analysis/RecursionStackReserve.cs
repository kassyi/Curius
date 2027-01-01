namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The bytes of stack that the check at the start of a function that can call itself asks for beyond the margin that
/// every check keeps (128 KiB): what runs until the next check, when it is large. That is the deepest chain of functions
/// that do not check the stack themselves, and the frame of the next function of the recursion, which is allocated
/// before its own check runs. A frame larger than the margin would otherwise end the process instead of failing the
/// call (#2665).
/// </summary>
/// <param name="Native">
/// The bytes on the native path, where the frame of the function itself is allocated already.
/// </param>
/// <param name="Managed">The bytes on the managed path, where its <c>stackalloc</c> runs after the check.</param>
internal readonly record struct RecursionStackReserve(long Native, long Managed)
{
    // [WHY] The margin covers a smaller amount on the smallest native stack too (16 KiB at CuriusNativeStackBytes =
    // 131072 on Linux), so the check of an ordinary function stays as it is
    private const long CoveredByMargin = 16 * 1024;

    /// <summary>
    /// The reserve of a function that uses <paramref name="bytes"/> until the next check; 0 where the margin covers them.
    /// </summary>
    public static RecursionStackReserve Create(StackBytes bytes) => new(Round(bytes.Native), Round(bytes.Managed));

    private static long Round(long bytes) => bytes <= CoveredByMargin ? 0 : bytes;
}
