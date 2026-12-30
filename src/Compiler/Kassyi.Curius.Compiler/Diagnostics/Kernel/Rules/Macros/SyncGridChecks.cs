namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.Macros;

/// <summary>
/// Checks <c>Gpu.SyncGrid</c>: the body is a lambda, the mode is a constant member of <c>GridSyncMode</c>, the kernel
/// is cooperative, and the statements of the body can be split at the grid syncs.
/// </summary>
internal static class SyncGridChecks
{
    /// <summary>
    /// Reports a body that is not a lambda, a mode that is not a constant member, a non-cooperative kernel, and
    /// statements the split cannot keep.
    /// </summary>
    public static void CheckSyncGrid(
        InvocationExpressionSyntax invocation,
        GpuMacroCall call,
        ref ValidationContext context)
    {
        if (call.HasBody)
        {
            CheckBody(invocation, ref context);
        }
        else
        {
            CheckMode(invocation, call, ref context);
        }

        CheckCooperative(invocation, ref context);
    }

    // Gpu.SyncGrid(body): the body is a lambda, and its statements can be split at the grid syncs
    private static void CheckBody(InvocationExpressionSyntax invocation, ref ValidationContext context)
    {
        if (!GpuCodeConstraints.TryGetSyncGridBody(invocation, out var body))
        {
            var args = invocation.ArgumentList.Arguments;
            if (args.Count >= 1)
            {
                context.ReportDiagnostic(
                    CuriusDiagnostics.UnsupportedSyntax,
                    args[0],
                    GpuCodeConstraints.SyncGridRequiresLambda);
            }

            return;
        }

        // A body flattened into an enclosing body is checked with the statements of that body
        if (!SyncGridBody.IsFlattenedIntoEnclosingBody(invocation, context.SemanticModel))
        {
            var statements = SyncGridBody.Flatten(body, context.SemanticModel);
            CheckGuardedStatements(statements, ref context);
            CheckReturnsWithValue(statements, ref context);
        }
    }

    private static void CheckCooperative(InvocationExpressionSyntax invocation, ref ValidationContext context)
    {
        if (context.MethodSymbol.HasAttribute(KnownAttributes.GpuKernel) &&
            !context.MethodSymbol.IsCooperativeKernel())
        {
            context.ReportDiagnostic(
                CuriusDiagnostics.SyncGridRequiresCooperativeKernel,
                invocation,
                context.MethodSymbol.Name);
        }
    }

    /// <summary>
    /// Reports, in a kernel that is not cooperative, each call to a device function that certainly reaches
    /// <c>Gpu.SyncGrid</c> (#694): the build of such a kernel on CUDA has a grid barrier that no cooperative launch
    /// backs, and the CPU paths throw when a thread reaches it.
    /// </summary>
    /// <remarks>
    /// A call that lies within another reported call (<c>A(B(x))</c>, or the constructor and the <c>Dispose</c> of one
    /// <c>using</c>) is reported once, at the outer one.
    /// </remarks>
    public static void CheckReachedFromKernel(MethodDeclarationSyntax kernel, ref ValidationContext context)
    {
        var method = context.MethodSymbol;
        if (!method.HasAttribute(KnownAttributes.GpuKernel) || method.IsCooperativeKernel())
        {
            return;
        }

        var body = (SyntaxNode?)kernel.Body ?? kernel.ExpressionBody;
        if (body is null)
        {
            return;
        }

        var model = context.SemanticModel;
        var compilation = model.Compilation;
        ImmutableArray<SyntaxNode>.Builder? reaching = null;
        foreach (var site in DirectCallees.Of([body], TypeArgumentMap.Of(method), compilation))
        {
            // A call of a local function is read where its body is written; a method group is a conversion, not a call
            if (site.Callee.MethodKind == MethodKind.LocalFunction ||
                DirectCallees.IsMethodGroupSite(site.Site, site.Callee, model) ||
                CalleeSite.IsOperatorMacro(site, compilation) ||
                !SuspensionAnalysis.ReachesGridBarrierCertainly(site.Callee, compilation))
            {
                continue;
            }

            (reaching ??= ImmutableArray.CreateBuilder<SyntaxNode>()).Add(site.Site);
        }

        if (reaching is null)
        {
            return;
        }

        for (var i = 0; i < reaching.Count; i++)
        {
            var site = reaching[i];
            if (IsOutermost(site, reaching))
            {
                context.ReportDiagnostic(CuriusDiagnostics.SyncGridRequiresCooperativeKernel, site, method.Name);
            }
        }
    }

    // The first of equal sites is the outermost; a site inside the span of another is not
    private static bool IsOutermost(SyntaxNode site, ImmutableArray<SyntaxNode>.Builder sites)
    {
        for (var i = 0; i < sites.Count; i++)
        {
            var other = sites[i];
            if (ReferenceEquals(other, site))
            {
                continue;
            }

            if (other.Span.Contains(site.Span) && (other.Span != site.Span || sites.IndexOf(other) < sites.IndexOf(site)))
            {
                return false;
            }
        }

        return true;
    }

    // [WHY] The CUDA build picks the barrier from the mode at compile time (GridSyncBarriers): a mode that is not a
    // constant, or names no member, has no barrier. Reported on every dialect alike, so that a kernel builds for all
    private static void CheckMode(
        InvocationExpressionSyntax invocation,
        GpuMacroCall call,
        ref ValidationContext context)
    {
        switch (GridSyncBarriers.Get(invocation, call, context.SemanticModel, out var modeArgument))
        {
            case GridSyncBarrier.NotConstant when modeArgument is not null:
                context.ReportDiagnostic(
                    CuriusDiagnostics.MacroArgumentMustBeConstant,
                    modeArgument,
                    GridSyncBarriers.ModeParameter,
                    GridSyncBarriers.MacroName);
                break;
            case GridSyncBarrier.Undefined when modeArgument is not null:
                context.ReportDiagnostic(
                    CuriusDiagnostics.UnsupportedSyntax,
                    modeArgument,
                    GridSyncBarriers.UndefinedMode);
                break;
        }
    }

    // [WHY] A return of the body sets a done flag and jumps past its statement; the later statements run in guards. A
    // goto across the gaps would skip the grid syncs and the guards, and a local that cannot be declared at the top of
    // the body would disappear inside its guard (#626)
    private static void CheckGuardedStatements(SyncGridStatements statements, ref ValidationContext context)
    {
        var model = context.SemanticModel;
        var gotos = ImmutableArray.CreateBuilder<GotoStatementSyntax>();
        for (var i = 0; i < statements.Elements.Length; i++)
        {
            var node = statements.Elements[i].Node;
            if (SyncGridBody.IsUnsplittable(node, model) && !statements.GetGuardBodies(i, model).IsEmpty)
            {
                context.ReportDiagnostic(
                    CuriusDiagnostics.UnsupportedSyntax,
                    node,
                    GpuCodeConstraints.SyncGridUnsplittableDeclaration);
            }

            SyncGridBody.AddGotosLeaving(node, gotos);
        }

        foreach (var jump in gotos)
        {
            context.ReportDiagnostic(
                CuriusDiagnostics.UnsupportedSyntax,
                jump,
                GpuCodeConstraints.SyncGridGotoAcrossGaps);
        }
    }

    // Defensive: the body is an Action, so C# rejects a return with a value as well
    private static void CheckReturnsWithValue(SyncGridStatements statements, ref ValidationContext context)
    {
        foreach (var element in statements.Elements)
        {
            if (!element.HasBodyReturn)
            {
                continue;
            }

            var nodes = element.Node.DescendantNodes(
                static n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax));
            foreach (var node in nodes)
            {
                if (node is ReturnStatementSyntax { Expression: not null } returnWithValue)
                {
                    context.ReportDiagnostic(
                        CuriusDiagnostics.UnsupportedSyntax,
                        returnWithValue,
                        GpuCodeConstraints.SyncGridReturnWithValue);
                }
            }
        }
    }
}
