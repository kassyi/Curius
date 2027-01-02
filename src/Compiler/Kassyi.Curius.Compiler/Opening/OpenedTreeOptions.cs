namespace Kassyi.Curius.Compiler.Opening;

/// <summary>
/// The answers of the .editorconfig for the opened trees: those for the tree of the user. The provider of the compiler
/// knows only the trees it was made with, and without its answer for generated code the nullable context of the whole
/// file would change.
/// </summary>
internal sealed class OpenedTreeOptions(SyntaxTreeOptionsProvider user) : SyntaxTreeOptionsProvider
{
    public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) =>
        user.IsGenerated(OpenedOrigins.GetUserTree(tree), cancellationToken);

    public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId,
        CancellationToken cancellationToken, out ReportDiagnostic severity) =>
        user.TryGetDiagnosticValue(OpenedOrigins.GetUserTree(tree), diagnosticId, cancellationToken, out severity);

    public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken,
        out ReportDiagnostic severity) =>
        user.TryGetGlobalDiagnosticValue(diagnosticId, cancellationToken, out severity);
}
