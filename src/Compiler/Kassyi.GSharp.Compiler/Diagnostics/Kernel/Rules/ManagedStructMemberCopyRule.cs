namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Warns about a <c>using</c> or a call of <c>Dispose</c> that runs a struct member whose managed copy G# cannot write
/// (GSH0140, <see cref="ManagedMemberObstacles"/>): the member holds a construct only the managed path rewrites (an
/// operator macro), and the struct cannot be named from the generated file, or its body names what the copy cannot reach.
/// </summary>
/// <remarks>
/// The CUDA dialect and the native CPU path run the user's member as it is, so the rule reports on the CPU dialect only,
/// as <see cref="FileLocalTypeRule"/> does.
/// </remarks>
internal sealed class ManagedStructMemberCopyRule : ISyntaxValidationRule<UsingStatementSyntax>,
    ISyntaxValidationRule<LocalDeclarationStatementSyntax>,
    ISyntaxValidationRule<InvocationExpressionSyntax>
{
    public static readonly ManagedStructMemberCopyRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(GSharpDiagnostics.ManagedCopyOfStructMemberUnavailable);

    private ManagedStructMemberCopyRule()
    {
    }

    public void Analyze(UsingStatementSyntax node, ref ValidationContext context) =>
        Check(node, node.Declaration?.GetLocation() ?? node.Expression?.GetLocation() ?? node.GetLocation(),
            ref context);

    public void Analyze(LocalDeclarationStatementSyntax node, ref ValidationContext context)
    {
        if (node.UsingKeyword.IsKind(SyntaxKind.UsingKeyword))
        {
            Check(node, node.Declaration.GetLocation(), ref context);
        }
    }

    public void Analyze(InvocationExpressionSyntax node, ref ValidationContext context) =>
        Check(node, node.GetLocation(), ref context);

    private static void Check(SyntaxNode node, Location location, ref ValidationContext context)
    {
        if (context.Dialect.IsCuda ||
            ManagedMemberAnalysis.GetReachedMember(node, context.SemanticModel) is not { } member)
        {
            return;
        }

        var compilation = context.SemanticModel.Compilation;
        var route = ManagedMemberRoutes.Of(member, compilation);
        var reason = route.Form switch
        {
            ManagedRouteForm.Unavailable => route.UnavailableReason,
            ManagedRouteForm.StaticDispose => ManagedMemberObstacles.FindAtSite(node, context.SemanticModel),
            _ => null
        };
        if (reason is null)
        {
            return;
        }

        context.ReportDiagnostic(
            GSharpDiagnostics.ManagedCopyOfStructMemberUnavailable,
            location,
            FileLocalNames.FormatMethod(member),
            ManagedMemberAnalysis.Describe(member, compilation),
            reason);
    }
}
