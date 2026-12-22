namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Warns where a kernel or device function runs a member that the managed path needs a copy of and has none
/// (CURI0135, <see cref="ManagedMemberCopies"/>): the managed path runs the member as the user wrote it, where an
/// operator macro calls its operator.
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
                FormatMember(block.Member),
                block.Obstacle.Reason,
                block.Obstacle.Advice);
        }
    }

    // A using statement holds its whole body: the resource is what disposes
    private static Location GetLocation(SyntaxNode site) =>
        (site is UsingStatementSyntax statement
            ? (SyntaxNode?)statement.Declaration ?? (SyntaxNode?)statement.Expression ?? statement
            : site).GetLocation();

    // N.S.P for an accessor, N.S constructor for a constructor, N.S.Dispose() for a method
    private static string FormatMember(IMethodSymbol member) =>
        member.AssociatedSymbol is IPropertySymbol property
            ? TypeLayoutCalculator.FormatTypeName(property.ContainingType) + "." +
              (property.IsIndexer ? "this[]" : property.Name)
            : member.MethodKind == MethodKind.Constructor
                ? TypeLayoutCalculator.FormatTypeName(member.ContainingType) + " constructor"
                : FileLocalNames.FormatMethod(member);
}
