namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Warns where a kernel or device function runs a member that the managed path needs a copy of and has none
/// (CURI0138, <see cref="ManagedMemberCopies"/>): the managed launch of a kernel that reaches it throws.
/// </summary>
/// <remarks>
/// Only the managed path of the CPU dialect copies C#, so the CUDA dialect reports nothing. The report is at the use in the
/// body that is analyzed, also when that use reaches the member through another member that has a copy: a struct member is
/// not analyzed on its own.
/// </remarks>
internal sealed class ManagedMemberCopyRule : ISyntaxValidationRule<MethodDeclarationSyntax>
{
    public static readonly ManagedMemberCopyRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(CuriusDiagnostics.MemberWithoutManagedCopy);

    private ManagedMemberCopyRule()
    {
    }

    public void Analyze(MethodDeclarationSyntax node, ref ValidationContext context)
    {
        if (context.Dialect.IsCuda)
        {
            return;
        }

        foreach (var block in ManagedMemberCopies.FindBlocks(context.MethodSymbol, context.SemanticModel.Compilation))
        {
            context.ReportDiagnostic(
                CuriusDiagnostics.MemberWithoutManagedCopy,
                GetLocation(block.Site),
                ManagedMemberCopies.FormatMember(block.Member),
                block.Obstacle.Reason,
                block.Obstacle.Advice);
        }
    }

    // A using statement holds its whole body: the resource is what disposes
    private static Location GetLocation(SyntaxNode site) =>
        (site is UsingStatementSyntax statement
            ? (SyntaxNode?)statement.Declaration ?? (SyntaxNode?)statement.Expression ?? statement
            : site).GetLocation();
}
