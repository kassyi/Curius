using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler.Opening;

/// <summary>
/// The failure to open a statement that is on the list (<see cref="DeconstructionScope"/>). The opened compilation is
/// made for the whole project, so an exception there would take the code of every method along. The statement carries
/// the failure instead, and the generator throws it when it translates the method, where it becomes CURI0048.
/// </summary>
internal static class OpeningFailure
{
    private const string Kind = "Curius.Opened.Failure";

    /// <summary><paramref name="statement"/> with <paramref name="exception"/> as the reason of its failure.</summary>
    public static T Mark<T>(T statement, Exception exception) where T : StatementSyntax =>
        statement.WithAdditionalAnnotations(new SyntaxAnnotation(Kind, InternalErrorSite.Describe(exception)));

    /// <summary>
    /// Throws when a statement of <paramref name="declaration"/> could not be opened. The method is never translated in
    /// its old form then.
    /// </summary>
    public static void ThrowIfMarked(MethodDeclarationSyntax declaration, FailureNode failureNode)
    {
        foreach (var node in declaration.GetAnnotatedNodes(Kind))
        {
            foreach (var annotation in node.GetAnnotations(Kind))
            {
                var failure = new InvalidOperationException($"a statement could not be opened: {annotation.Data}");
                failureNode.Record(node, failure);
                throw failure;
            }
        }
    }
}
