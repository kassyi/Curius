namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The decision of <see cref="CallTargetClassifier.Classify"/>: the kind of the target and, for a failure, the text of
/// its diagnostic.
/// </summary>
/// <param name="Kind">What the call calls.</param>
/// <param name="Method">
/// The method in the message: <c>Type.Method</c> for CURI0107 and CURI0054, with its parameters for CURI0109; empty for
/// CURI0003.
/// </param>
/// <param name="Detail">
/// The reason of CURI0107, the end of the CURI0109 message (what the dialect implements instead; empty when there is
/// nothing to add), or the syntax of CURI0003; empty for CURI0002.
/// </param>
/// <param name="Dialect">The dialect that has no implementation (CURI0109, CURI0054).</param>
/// <param name="ReportAt">
/// Where a failure is reported when it is not the call itself: the body argument of a misused macro.
/// </param>
internal readonly record struct CallTargetPlan(
    CallTargetKind Kind,
    string Method = "",
    string Detail = "",
    string Dialect = "",
    SyntaxNode? ReportAt = null)
{
    /// <summary>Whether the call cannot be emitted and is reported.</summary>
    public bool IsFailure => Kind is CallTargetKind.Unemitted or CallTargetKind.Unmapped or
        CallTargetKind.MisusedMacro or CallTargetKind.NameofString or CallTargetKind.Unbound;

    /// <summary>The diagnostic of a failure, or the warning of an intrinsic the dialect does not implement.</summary>
    /// <exception cref="InvalidOperationException">The plan is neither a failure nor such an intrinsic.</exception>
    public DiagnosticDescriptor Descriptor => Kind switch
    {
        CallTargetKind.Unemitted => CuriusDiagnostics.UnmarkedMethodCalledFromGpuCode,
        CallTargetKind.Unmapped => CuriusDiagnostics.UnmappedMethodCalledFromGpuCode,
        CallTargetKind.MisusedMacro or CallTargetKind.Unbound => CuriusDiagnostics.UnsupportedSyntax,
        CallTargetKind.NameofString => CuriusDiagnostics.StringNotSupported,
        CallTargetKind.UnsupportedIntrinsic => CuriusDiagnostics.IntrinsicNotImplementedByDialect,
        _ => throw new InvalidOperationException($"A call target of kind {Kind} is not reported.")
    };

    /// <summary>The arguments of the message of <see cref="Descriptor"/>.</summary>
    public object[] MessageArgs => Kind switch
    {
        CallTargetKind.Unmapped => [Method, Dialect, Detail],
        CallTargetKind.MisusedMacro or CallTargetKind.Unbound => [Detail],
        CallTargetKind.NameofString => [],
        CallTargetKind.UnsupportedIntrinsic => [Method, Dialect],
        _ => [Method, Detail]
    };
}
