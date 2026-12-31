namespace Kassyi.Curius.Compiler.Opening;

/// <summary>
/// Lets an analyzer look at a GPU method in its opened form (<see cref="OpenedSources"/>), so that it judges the
/// statements that are translated, and report in the source of the user.
/// </summary>
internal static class OpenedAnalysis
{
    /// <summary>
    /// Whether <paramref name="context"/> is about a node of a GPU method that <see cref="TryMove"/> moves: the action
    /// for the declaration of the method looks at the node in the opened form.
    /// </summary>
    public static bool IsMoved(SyntaxNodeAnalysisContext context) =>
        DeconstructionScope.IsOn(context.Node.SyntaxTree) &&
        context.Node.FirstAncestorOrSelf<MethodDeclarationSyntax>() is { } method && IsMoved(context, method);

    /// <summary>
    /// The analysis of the declaration of <paramref name="context"/> in the opened compilation, when it is one of a GPU
    /// function and the opened compilation is another one.
    /// </summary>
    public static bool TryMove(SyntaxNodeAnalysisContext context, out SyntaxNodeAnalysisContext moved)
    {
        moved = context;
        if (!IsMoved(context, context.Node))
        {
            return false;
        }

        var (node, model) = OpenedSources.Map(context.Node, context.SemanticModel);
        var seen = new HashSet<(string Id, Location Location, string Message)>();
#pragma warning disable CS0618 // The analysis goes on in another compilation, inside the action that the compiler runs
        moved = new SyntaxNodeAnalysisContext(node, model.GetDeclaredSymbol(node), model, context.Options,
            diagnostic =>
            {
                var user = ToUser(diagnostic);

                // Two statements of one opened assignment can stand for the same place
                if (seen.Add((user.Id, user.Location, user.GetMessage(CultureInfo.InvariantCulture))))
                {
                    context.ReportDiagnostic(user);
                }
            }, static _ => true, context.CancellationToken);
#pragma warning restore CS0618
        return true;
    }

    /// <summary>The analysis of <paramref name="node"/>, a node inside the one of <paramref name="moved"/>.</summary>
#pragma warning disable CS0618 // As in TryMove
    public static SyntaxNodeAnalysisContext At(SyntaxNodeAnalysisContext moved, SyntaxNode node) =>
        new(node, moved.ContainingSymbol, moved.SemanticModel, moved.Options, moved.ReportDiagnostic,
            static _ => true, moved.CancellationToken);
#pragma warning restore CS0618

    /// <summary>The diagnostic with its locations in the source of the user.</summary>
    public static Diagnostic ToUser(Diagnostic diagnostic)
    {
        var location = OpenedOrigins.ToUser(diagnostic.Location);
        if (location == diagnostic.Location)
        {
            return diagnostic;
        }

        var additional = ImmutableArray.CreateBuilder<Location>(diagnostic.AdditionalLocations.Count);
        foreach (var other in diagnostic.AdditionalLocations)
        {
            additional.Add(OpenedOrigins.ToUser(other));
        }

        var descriptor = diagnostic.Descriptor;
        return Diagnostic.Create(descriptor.Id, descriptor.Category,
            diagnostic.GetMessage(CultureInfo.InvariantCulture), diagnostic.Severity, descriptor.DefaultSeverity,
            descriptor.IsEnabledByDefault, diagnostic.WarningLevel, descriptor.Title, descriptor.Description,
            descriptor.HelpLinkUri, location, additional, descriptor.CustomTags, diagnostic.Properties);
    }

    // The switch comes first, which costs nothing when it is off. The opened compilation is asked for by GPU functions
    // only: every other thread waits while it is made
    private static bool IsMoved(SyntaxNodeAnalysisContext context, SyntaxNode member) =>
        DeconstructionScope.IsOn(member.SyntaxTree) &&
        context.SemanticModel.GetDeclaredSymbol(member) is IMethodSymbol symbol &&
        GpuExecutionSpace.IsGpuFunction(symbol) &&
        OpenedSources.Of(context.SemanticModel.Compilation) != context.SemanticModel.Compilation;
}
