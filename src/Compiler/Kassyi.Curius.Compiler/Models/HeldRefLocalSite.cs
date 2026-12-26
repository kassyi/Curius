namespace Kassyi.Curius.Compiler.Models;

/// <summary>
/// Where a <c>ref</c> local is declared that the CPU state machine would keep in its frame and CURI0039 does not report
/// (<see cref="HeldRefLocal"/> without <see cref="HeldRefLocal.IsReportedLive"/>): the generator reports CURI0003 there
/// on a CPU dialect build (#1640). Also where a span local carries a value from one state into another
/// (<see cref="LoweredStateMachine.SpansAcrossStates"/>) or a changed parameter loses its change at a split
/// (<see cref="LoweredStateMachine.ParametersAcrossStates"/>), which the generator reports as CURI0039
/// (<see cref="SpanName"/>). Also where a call splits the state machine but no pass split its statement
/// (<see cref="LoweredStateMachine.UnsplitPoints"/>), which the generator reports as CURI0062
/// (<see cref="SplitCallee"/>). Also where a goto jumps to the inner label of chained labels from another state
/// (<see cref="ChainedLabelJumpChecks.FindReported"/>), which the generator reports as CURI0121 (<see cref="Label"/>),
/// from the generator alone: the analyzer does not report it, as an IDE would show the same diagnostic of both twice.
/// A goto across a barrier is not a site: CURI0040 is the analyzer's alone.
/// </summary>
/// <remarks>
/// Values only (the path and the spans of the declaration), so a result taken from the cache never refers to an earlier
/// compilation.
/// </remarks>
/// <param name="Path">
/// The file of the declaration, or empty when its tree has no path or it has no source location.
/// </param>
/// <param name="TreeOrdinal">
/// The position of its tree in the compilation, which finds a tree without a path (one built in memory); -1 when it has
/// no source location.
/// </param>
/// <param name="Span">The span of the declared identifier.</param>
/// <param name="LineSpan">Its lines and columns.</param>
/// <param name="SpanName">
/// The name of the span local or parameter for CURI0039, or empty for a ref local (CURI0003).
/// </param>
/// <param name="Label">The inner label that the goto names, for CURI0121; empty otherwise.</param>
/// <param name="OuterLabel">The first label of the chain, for CURI0121; empty otherwise.</param>
/// <param name="SplitCallee">The name of the call that is not split, for CURI0062; empty otherwise.</param>
/// <param name="SplitCalleeKind">What CURI0062 says of that call; empty otherwise.</param>
internal readonly record struct HeldRefLocalSite(string Path, int TreeOrdinal, TextSpan Span, LinePositionSpan LineSpan,
    string SpanName = "", string Label = "", string OuterLabel = "", string SplitCallee = "", string SplitCalleeKind = "")
{
    /// <summary>Whether this is a goto of CURI0121, which the managed state machines of exported device code need too.</summary>
    public bool IsChainedLabelGoto => Label.Length > 0;

    /// <summary>
    /// The sites of the held ref locals of <paramref name="lowered"/> that CURI0039 does not report, in the order of the
    /// frame, then the span locals and parameters across states, the calls that are not split and that the analyzer does
    /// not report, and the gotos of CURI0121; empty for a body without a state machine.
    /// </summary>
    public static EquatableArray<HeldRefLocalSite> Collect(LoweredStateMachine? lowered, SemanticModel semanticModel,
        MethodDeclarationSyntax declaration)
    {
        if (lowered is null ||
            (lowered.HeldRefLocals.IsEmpty && lowered.SpansAcrossStates.IsEmpty &&
             lowered.ParametersAcrossStates.IsEmpty && lowered.UnsplitPoints.IsEmpty &&
             lowered.GotosToChainedLabelsAcrossStates.IsEmpty))
        {
            return default;
        }

        var sites = ImmutableArray.CreateBuilder<HeldRefLocalSite>();
        foreach (var finding in StateMachineOnlyFormFinder.FindHeldRefForms(lowered, semanticModel))
        {
            // A finding of the lowering always has its node (HeldRefLocal: the ref local; HeldRefStruct: the span or the
            // parameter). Skipping one without it would drop a site without a diagnostic, so it is an internal error
            if (finding.Node is not { } node)
            {
                throw new InvalidOperationException(
                    $"{finding.Form} finding at {finding.Location} has no syntax node.");
            }

            sites.Add(finding.Form == StateMachineOnlyForm.HeldRefStruct
                ? Create(node, semanticModel) with { SpanName = finding.Name }
                : Create(node, semanticModel));
        }

        // [WHY] One diagnostic for one mistake: a split point that the analyzer reports where it is written is not
        // reported again. The end of a branch is reported only when no call is left unsplit, as it is a consequence
        // of the same statement
        var hasUnsplitCall = lowered.UnsplitPoints
            .AsStackEnumerable()
            .Any(static call => !BarrierHelper.IsReconvergence(call));
        foreach (var finding in StateMachineOnlyFormFinder.FindUnsplitPoints(lowered, semanticModel))
        {
            if (finding.Node is InvocationExpressionSyntax call &&
                ((hasUnsplitCall && BarrierHelper.IsReconvergence(call)) ||
                 SplitPointPlacement.IsReportedInSource(call, semanticModel)))
            {
                continue;
            }

            sites.Add(Create(finding.Location, semanticModel.Compilation) with
            {
                SplitCallee = finding.Name,
                SplitCalleeKind = finding.Detail
            });
        }

        foreach (var (location, jump) in
                 ChainedLabelJumpChecks.FindReported(declaration, semanticModel, lowered))
        {
            sites.Add(Create(location, semanticModel.Compilation) with
            {
                Label = jump.Label,
                OuterLabel = jump.OuterLabel
            });
        }

        return sites.ToImmutable().AsEquatableArray();
    }

    /// <summary>
    /// Reports CURI0003 (<see cref="GpuCodeConstraints.RefLocalHeldByCpuStateMachine"/>), CURI0039 for a span local,
    /// CURI0062 for a call that is not split, or CURI0121 for a goto, at this site: in the syntax tree of
    /// <paramref name="compilation"/> that holds it, so that the editor marks it.
    /// </summary>
    public void Report(SourceProductionContext context, Compilation compilation,
        string refStructReasonTail = StackOnlyExecution.DefaultRefStructReason) =>
        context.ReportDiagnostic(CreateDiagnostic(compilation, refStructReasonTail));

    /// <summary>
    /// Creates CURI0003 (<see cref="GpuCodeConstraints.RefLocalHeldByCpuStateMachine"/>), CURI0039 for a span local,
    /// CURI0062 for a call that is not split, or CURI0121 for a goto, at this site: in the syntax tree of
    /// <paramref name="compilation"/> that holds it.
    /// </summary>
    public Diagnostic CreateDiagnostic(Compilation compilation,
        string refStructReasonTail = StackOnlyExecution.DefaultRefStructReason)
    {
        var location = SourceSiteLocations.Create(compilation, Path, TreeOrdinal, Span, LineSpan);
        return IsChainedLabelGoto
            ? Diagnostic.Create(CuriusDiagnostics.GotoToChainedLabelAcrossStates, location, Label, OuterLabel)
            : SpanName.Length > 0
                ? Diagnostic.Create(CuriusDiagnostics.CrossBarrierRefStructProhibited, location, SpanName,
                    refStructReasonTail)
                : SplitCallee.Length > 0
                    ? Diagnostic.Create(CuriusDiagnostics.SuspendingCallInUnsupportedContext, location, SplitCallee,
                        StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SplitPointInUnsplitStatement),
                        SplitCalleeKind)
                    : Diagnostic.Create(CuriusDiagnostics.UnsupportedSyntax, location,
                        GpuCodeConstraints.RefLocalHeldByCpuStateMachine);
    }

    /// <summary>Resolves the method declaration and symbol enclosing this site in <paramref name="compilation"/>.</summary>
    public bool TryFindEnclosingMethod(
        Compilation compilation,
        [NotNullWhen(true)] out IMethodSymbol? method,
        [NotNullWhen(true)] out MethodDeclarationSyntax? declaration,
        [NotNullWhen(true)] out SemanticModel? semanticModel)
    {
        if (SourceSiteLocations.FindTree(compilation, Path, TreeOrdinal) is { } tree &&
            tree.GetRoot().FindNode(Span, getInnermostNodeForTie: true)
                .FirstAncestorOrSelf<MethodDeclarationSyntax>() is { } foundDecl)
        {
            var model = compilation.GetCachedSemanticModel(tree);
            if (model.GetDeclaredSymbol<IMethodSymbol>(foundDecl) is { } foundMethod)
            {
                method = foundMethod.PartialDefinitionPart ?? foundMethod;
                declaration = foundDecl;
                semanticModel = model;
                return true;
            }
        }

        method = null;
        declaration = null;
        semanticModel = null;
        return false;
    }

    /// <summary>
    /// Where CURI0003 or CURI0039 is reported for the declarator <paramref name="declarator"/> of a lowered body: the
    /// identifier it declares, in the user's source (<see cref="SemanticModelExtensions.GetReportLocation"/>).
    /// </summary>
    internal static Location IdentifierLocation(SyntaxNode declarator, SemanticModel semanticModel) =>
        NarrowToIdentifier(semanticModel.GetReportLocation(declarator));

    private static Location NarrowToIdentifier(Location location) =>
        location.SourceTree is { } tree ? Location.Create(tree, IdentifierSpan(tree, location.SourceSpan)) : location;

    // The identifier of the declarator (<name> = <initializer>), or of the foreach statement whose iteration variable
    // ForEachRewriter declared, at span; otherwise span
    private static TextSpan IdentifierSpan(SyntaxTree tree, TextSpan span) =>
        tree.GetRoot().FindNode(span) switch
        {
            VariableDeclaratorSyntax declarator => declarator.Identifier.Span,
            ForEachStatementSyntax forEach => forEach.Identifier.Span,
            ParameterSyntax parameter => parameter.Identifier.Span,
            _ => span
        };

    // The site of <node> at its report location. A node of a closed copy of a generic declaration reports in the user's
    // tree, which the derived compilation of the copy does not hold: the ordinal is that of the copy's tree, which
    // replaced the user's tree at the same position, so that a tree without a path is still found
    private static HeldRefLocalSite Create(SyntaxNode node, SemanticModel semanticModel)
    {
        var site = Create(semanticModel.GetReportLocation(node), semanticModel.Compilation);
        return site.TreeOrdinal < 0 && site.Path.Length == 0 &&
               semanticModel.GetCompilationNode(node) is { SyntaxTree: var tree }
            ? site with { TreeOrdinal = SemanticModelExtensions.GetSyntaxTreeOrdinal(semanticModel.Compilation, tree) }
            : site;
    }

    // The site of the declared identifier, as CURI0039 reports it: location is a declarator (<name> = <initializer>), or
    // the foreach statement whose iteration variable ForEachRewriter declared; otherwise the whole location
    private static HeldRefLocalSite Create(Location location, Compilation compilation)
    {
        if (location.SourceTree is not { } tree)
        {
            return new HeldRefLocalSite("", -1, default, default);
        }

        var span = IdentifierSpan(tree, location.SourceSpan);
        var lineSpan = tree.GetLineSpan(span);
        var ordinal = SemanticModelExtensions.GetSyntaxTreeOrdinal(compilation, tree);
        return new HeldRefLocalSite(lineSpan.Path, ordinal, span, lineSpan.Span);
    }
}
