namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the calls of the <c>[GpuDeviceFunction]</c> members that are written as plain functions of their struct (a
/// property or indexer accessor, a conversion, <c>operator true</c>) and that reach a barrier.
/// </summary>
/// <remarks>
/// [WHY] Such a member has no frame, so the CPU state machine cannot split it, but on a stack of its own a GPU thread
/// waits in any call (#3426). The choice of the CPU model, the analyzer and the writer of the state machine form ask
/// this class, so that no path calls such a member without a wait.
/// </remarks>
internal static class SuspendingStructMembers
{
    /// <summary>
    /// Whether <paramref name="site"/> calls a member without a frame of its own that reaches a barrier or a warp
    /// collective.
    /// </summary>
    // The kinds that have a frame are the ones listed: a kind that is not listed counts as a member without one
    public static bool IsSite(CalleeSite site, Compilation compilation) =>
        site.Callee.MethodKind is not (MethodKind.Ordinary or MethodKind.ReducedExtension or MethodKind.LocalFunction
            or MethodKind.AnonymousFunction) &&
        site.Callee.HasDeviceFunctionAttribute() &&
        SuspensionAnalysis.IsSuspendingFunction(site.Callee, compilation);

    /// <summary>
    /// Whether <paramref name="member"/> waits at block barriers only, which the stack forms run. A grid barrier or a
    /// warp collective in a struct member is CURI0062 on every model (<c>StructMemberSuspendingCall</c>).
    /// </summary>
    public static bool WaitsAtBlockBarriersOnly(IMethodSymbol member, Compilation compilation) =>
        !SuspensionAnalysis.ReachesGridBarrierOnStack(member, compilation) &&
        !SuspensionAnalysis.ReachesWarpShuffleOnStack(member, compilation) &&
        !SuspensionAnalysis.ReachesActiveMaskOnStack(member, compilation);

    /// <summary>The calls in <paramref name="body"/> for which <see cref="IsSite"/> holds, in source order.</summary>
    public static ImmutableArray<CalleeSite> Find(SyntaxNode body, TypeArgumentMap typeArguments,
        Compilation compilation)
    {
        var found = ImmutableArray.CreateBuilder<CalleeSite>();
        foreach (var site in DirectCallees.Of([body], typeArguments, compilation))
        {
            if (IsSite(site, compilation))
            {
                found.Add(site);
            }
        }

        return found.ToImmutable();
    }
}
