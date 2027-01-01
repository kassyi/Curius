using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the calls of the members that are written as plain functions of their struct (a constructor, a property or
/// indexer accessor, a conversion, <c>operator true</c>) and that reach a barrier, with or without
/// <c>[GpuDeviceFunction]</c>, in this assembly or another one.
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
    public static bool IsSite(CalleeSite site, Compilation compilation) =>
        IsWithoutFrame(site.Callee) &&
        SuspensionAnalysis.IsSuspendingFunction(site.Callee, compilation) &&
        !DirectCallees.IsMethodGroupSite(
            site.Site,
            site.Callee,
            compilation.GetCachedSemanticModel(site.Site.SyntaxTree));

    /// <summary>
    /// The members of <paramref name="type"/> that wait, as documentation comment IDs, for the record of an exported
    /// struct: another assembly sees no body of them. The device functions with a frame have records of their own.
    /// </summary>
    public static EquatableArray<string> ListWaitingMembers(INamedTypeSymbol type, Compilation compilation)
    {
        var members = ImmutableArray.CreateBuilder<string>();
        foreach (var member in type.GetMembers())
        {
            if (member is IMethodSymbol { IsImplicitlyDeclared: false } method &&
                IsWithoutFrame(method) &&
                SuspensionAnalysis.IsSuspendingFunction(method, compilation) &&
                method.OriginalDefinition.GetDocumentationCommentId() is { } id)
            {
                members.Add(id);
            }
        }

        return members.Count == 0 ? default : members.ToImmutable().AsEquatableArray();
    }

    // The kinds that have a frame are the ones listed: a kind that is not listed counts as a member without one. A
    // member needs no attribute to be written with its struct
    private static bool IsWithoutFrame(IMethodSymbol callee) => callee.MethodKind switch
    {
        MethodKind.LocalFunction or MethodKind.AnonymousFunction => false,
        MethodKind.Ordinary or MethodKind.ReducedExtension when callee.HasDeviceFunctionAttribute() => false,
        _ => callee.HasDeviceFunctionAttribute() || SuspensionAnalysis.IsEmittedStructMember(callee)
    };

    /// <summary>
    /// Whether <paramref name="member"/> waits at block barriers only, which the stack forms run. A grid barrier or a
    /// warp collective in a struct member is CURI0062 on every model (<c>StructMemberSuspendingCall</c>).
    /// </summary>
    public static bool WaitsAtBlockBarriersOnly(IMethodSymbol member, Compilation compilation) =>
        !SuspensionAnalysis.ReachesGridBarrierOnStack(member, compilation) &&
        !SuspensionAnalysis.ReachesWarpShuffleOnStack(member, compilation) &&
        !SuspensionAnalysis.ReachesActiveMaskOnStack(member, compilation);

    /// <summary>
    /// The calls in <paramref name="body"/> of members that wait at a block barrier, in source order. A member with
    /// another split is left out: it is reported in its own body, on every model.
    /// </summary>
    public static ImmutableArray<CalleeSite> Find(SyntaxNode body, TypeArgumentMap typeArguments,
        Compilation compilation)
    {
        var found = ImmutableArray.CreateBuilder<CalleeSite>();
        foreach (var site in DirectCallees.Of([body], typeArguments, compilation))
        {
            if (IsSite(site, compilation) && WaitsAtBlockBarriersOnly(site.Callee, compilation))
            {
                found.Add(site);
            }
        }

        return found.ToImmutable();
    }
}
