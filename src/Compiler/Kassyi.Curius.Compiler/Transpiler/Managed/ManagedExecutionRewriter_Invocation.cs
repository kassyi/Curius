namespace Kassyi.Curius.Compiler.Transpiler;

internal sealed partial class ManagedExecutionRewriter
{
    // A block barrier or a warp collective of a stack form, a call of the user's code (qualified, routed, with its
    // caller information and, in a stack form, the frame of a device function that reaches a warp collective) or a
    // resume call of the lowered state machine (RewriteResumeCall)
    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        // The test of a lowered user-defined && or ||: <accessor of operator false or true>([in] <left>)
        if (node.Expression is IdentifierNameSyntax { Identifier.ValueText: CuriusInternalNames.Lowering.TruthTest })
        {
            var test = OperatorMacroSyntax.GetTruthTest(node, semanticModel)
                       ?? throw new InvalidOperationException(
                           "Curius: internal error: a truth test without its operator (please report this Curius bug).");
            var operand = (Visit(node.ArgumentList.Arguments[0].Expression) as ExpressionSyntax
                           ?? node.ArgumentList.Arguments[0].Expression).WithoutTrivia();
            return ManagedOperatorMacroExpander.CreateTruthTestCall(test, operand, accessors)
                .WithTriviaFrom(node);
        }

        // Math.DivRem(a, b, out r) that may divide the minimum by -1 gives the GPU result (ManagedDivision):
        // global::Kassyi.Curius.Core.ManagedGpuContext.<helper>(<a>, <b>, out <r>)
        if (ManagedDivision.Plan(node, semanticModel) is { Form: ManagedDivisionForm.Call } divRem &&
            base.VisitInvocationExpression(node) is InvocationExpressionSyntax divRemCall)
        {
            return divRemCall.WithExpression(ManagedNames.CreateMemberAccess(divRem.Helper)
                .WithTriviaFrom(divRemCall.Expression));
        }

        if (TryRewriteStackBarrier(node) is { } stackBarrier)
        {
            return stackBarrier;
        }

        if (TryRewriteStackWarp(node) is { } stackWarp)
        {
            return stackWarp;
        }

        if (node.Expression is not IdentifierNameSyntax
            {
                Identifier.ValueText: CuriusInternalNames.SuspendingCall.ResumeCall
            })
        {
            var result = AddWarpFrameArgument(node, AddCallerInfoArguments(node,
                ManagedNameQualifier.TryRewriteInvocation(node, this, semanticModel) is { } rewritten
                    ? RouteExtensionCall(node, rewritten)
                    : base.VisitInvocationExpression(node)));
            return ManagedRewriteClassifier.IsSequentialSum(node, semanticModel) &&
                   result is InvocationExpressionSyntax sumCall
                ? RewriteSequentialSum(sumCall)
                : result;
        }

        return RewriteResumeCall(node);
    }

    // In a stack form, a warp collective becomes the one call of the managed stack model that publishes, waits for the
    // lanes of the mask and reads, with the frame, the site, the place and the keys of its instance first and the user's
    // arguments after them (named ones keep their names: the parameters have the names of the API):
    // global::Kassyi.Curius.Core.ManagedGpuContext.__curius_stack_warp_<kind>[<T>](__curius_warp_frame, <site>,
    //     "<place>", <keys>, <arguments>); null for any other call
    private InvocationExpressionSyntax? TryRewriteStackWarp(InvocationExpressionSyntax node)
    {
        if (bodyKind != ManagedBodyKind.StackBody ||
            semanticModel.GetSymbol(node) is not IMethodSymbol method ||
            SyncIntrinsicClassifier.Classify(method) is not { Kind: SyncIntrinsicKind.WarpShuffle } intrinsic)
        {
            return null;
        }

        var layout = WarpLayout ?? throw new InvalidOperationException(
            $"Curius: internal error: a stack form without a warp layout reaches {method.Name} " +
            "(please report this Curius bug).");
        var shape = WarpShuffleShape.ForKind(intrinsic.Shuffle);
        var site = layout.GetSite(node);
        var place = SourcePlace.Format(semanticModel, node);
        // [WHY] The scope argument of Warp.ActiveMask(ActiveMaskScope) names what the call gives up on the GPU: the CPU
        // returns the value of Warp.ActiveMask(), and the entry has no parameter for it (the CUDA rule drops it too)
        var visited = SyncIntrinsicClassifier.IsWarpActiveMask(method)
            ? SyntaxFactory.ArgumentList()
            : Visit(node.ArgumentList) as ArgumentListSyntax ?? node.ArgumentList;
        var arguments = visited.Arguments
            .Insert(0, SyntaxFactory.Argument(SyntaxFactory.IdentifierName(CuriusInternalNames.StackWarp.Frame)))
            .Insert(1, SyntaxFactory.Argument(
                SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(site))))
            .Insert(2, SyntaxFactory.Argument(
                SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(place))))
            .Insert(3, SyntaxFactory.Argument(CreateStackWarpKeys(node)));
        return SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(CreateStackWarpName(shape.StackFunction, method)),
            visited.WithArguments(arguments)
        ).WithTriviaFrom(node);
    }

    // The entry of a collective whose value has the type of the API overload (a shuffle, a reduction, a match) takes it
    // as its type argument, so that the value is converted as the user's call converts it (a short passed to the int
    // overload stays an int): __curius_stack_warp_<kind><T>; a vote or Gpu.SyncWarp: __curius_stack_warp_<kind>
    private static SimpleNameSyntax CreateStackWarpName(string stackFunction, IMethodSymbol method)
    {
        if (method.Parameters.Length < 2 ||
            method.Parameters[WarpShuffleShape.ShuffleValuePosition].Type.SpecialType == SpecialType.System_Boolean)
        {
            return SyntaxFactory.IdentifierName(stackFunction);
        }

        using var writer = new SourceWriter();
        writer.AppendCsharpTypeName(method.Parameters[WarpShuffleShape.ShuffleValuePosition].Type);
        return SyntaxFactory.GenericName(
            SyntaxFactory.Identifier(stackFunction),
            SyntaxFactory.TypeArgumentList(
                SyntaxFactory.SingletonSeparatedList(SyntaxFactory.ParseTypeName(writer.ToString())))
        );
    }

    // __curius_stack_warp_keys(__curius_warp_frame, __curius_iteration_<n>...): the pass counters of the loops
    // around the call of a lowered body (WarpIterationKeyInserter), which the call writes after the keys of its callers; the
    // number of keys of its instance
    private static ExpressionSyntax CreateStackWarpKeys(InvocationExpressionSyntax node)
    {
        if (WarpIterationKeys.IsUnknown(node))
        {
            return SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression,
                SyntaxFactory.Literal(WarpIterationKeys.UnknownDepth));
        }

        var arguments = SyntaxFactory.SeparatedList<ArgumentSyntax>()
            .Add(SyntaxFactory.Argument(SyntaxFactory.IdentifierName(CuriusInternalNames.StackWarp.Frame)));
        if (WarpIterationKeys.TryGet(node, out var counters))
        {
            foreach (var counter in counters)
            {
                arguments = arguments.Add(
                    SyntaxFactory.Argument(SyntaxFactory.IdentifierName(WarpIterationKeys.GetName(counter))));
            }
        }

        return SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(CuriusInternalNames.StackWarp.Keys),
            SyntaxFactory.ArgumentList(arguments));
    }

    // In a stack form, the call of a device function that reaches a warp collective passes the offset of its frame
    // first (WarpFrameLayout), after saving the number of keys of its callers and of the loops around the call at it:
    // <call>(__curius_stack_warp_enter(__curius_warp_frame, <offset>, <keys>), <arguments>)
    private SyntaxNode? AddWarpFrameArgument(InvocationExpressionSyntax node, SyntaxNode? visited)
    {
        if (WarpLayout is not { } layout ||
            visited is not InvocationExpressionSyntax call ||
            semanticModel.GetSymbol(node) is not IMethodSymbol callee ||
            SyncIntrinsicClassifier.Classify(callee).Kind == SyncIntrinsicKind.WarpShuffle ||
            !SuspensionAnalysis.ReachesWarpShuffleOnStack(callee, semanticModel.Compilation))
        {
            return visited;
        }

        // __curius_stack_warp_enter(__curius_warp_frame, <offset>, <keys>)
        var frame = SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(CuriusInternalNames.StackWarp.Enter),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(
            [
                SyntaxFactory.Argument(SyntaxFactory.IdentifierName(CuriusInternalNames.StackWarp.Frame)),
                SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression,
                    SyntaxFactory.Literal(layout.GetCallOffset(node)))),
                SyntaxFactory.Argument(CreateStackWarpKeys(node))
            ])));
        return call.WithArgumentList(
            call.ArgumentList.WithArguments(call.ArgumentList.Arguments.Insert(0, SyntaxFactory.Argument(frame))));
    }

    // __curius_resume(Foo(args), n[, target]) becomes Class.__curius_statemachine_Foo(args,
    // __curius_ctx.__curius_call_frame_n[, ref target]), or Class.__curius_enter_Foo(args, ref
    // __curius_ctx.__curius_call_frame_n[, ref target]) for a frame held as an object
    private InvocationExpressionSyntax RewriteResumeCall(InvocationExpressionSyntax node)
    {
        var arguments = node.ArgumentList.Arguments;
        if (arguments[0].Expression is not InvocationExpressionSyntax call ||
            arguments[1].Expression is not LiteralExpressionSyntax frameIndex ||
            semanticModel.GetSymbol(call) is not IMethodSymbol callee)
        {
            throw new InvalidOperationException("A lowered resume call does not wrap a call to a device function.");
        }

        var callArguments = SyntaxFactory.SeparatedList<ArgumentSyntax>();
        var written = call.ArgumentList.Arguments;

        // The arguments of an expanded params parameter go into one collection expression, which C# evaluates in the
        // written order as it does the arguments; the declaration of the parameter is CURI0034
        var expandedFrom = ArgumentMatchingHelper.FindExpandedParamsArgument(written, callee, call, semanticModel) is null
            ? -1
            : callee.Parameters.Length - 1;
        var (single, expanded) = SplitExpandedArguments(written, callee, expandedFrom);
        var argumentsByParameter = ArgumentMatchingHelper.MatchArgumentsToParameters(single, callee);
        for (var i = 0; i < argumentsByParameter.Length; i++)
        {
            if (i == expandedFrom)
            {
                callArguments = callArguments.Add(SyntaxFactory.Argument(CollectExpandedArguments(expanded)));
                continue;
            }

            if (argumentsByParameter[i] is not { } argument)
            {
                callArguments = callArguments.Add(
                    SyntaxFactory.Argument(
                        ArgumentMatchingHelper.CreateOmittedArgument(callee.Parameters[i], call, semanticModel)));
                continue;
            }

            // The frame and the result follow the user's arguments, so every argument is passed by position
            var visited = (Visit(argument) as ArgumentSyntax ?? argument).WithNameColon(null);
            callArguments = callArguments.Add(visited.RefKindKeyword.IsKind(SyntaxKind.OutKeyword)
                ? visited.WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword))
                : visited);
        }

        var throughEntry = frameIndex.Token.Value is int index && index < _callFrames.Length
            ? _callFrames[index].ThroughEntry
            : throw new InvalidOperationException(
                $"A resume call names frame {frameIndex.Token.ValueText}, which the context does not hold.");
        callArguments = callArguments.Add(CreateFrameArgument(frameIndex.Token.ValueText, throughEntry));

        if (arguments.Count > 2)
        {
            var target = Visit(arguments[2].Expression) as ExpressionSyntax ?? arguments[2].Expression;
            callArguments = callArguments.Add(SyntaxFactory.Argument(target)
                .WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword)));
        }

        var prefix = throughEntry
            ? CuriusInternalNames.SuspendingCall.EnterPrefix
            : CuriusInternalNames.Kernel.StateMachinePrefix;
        return SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression(ManagedStateMachineEmitter.GetDeviceFunctionMember(callee, prefix)),
            SyntaxFactory.ArgumentList(callArguments));
    }

    // The arguments that the expanded params parameter at paramsOrdinal receives, and the others; all of them are
    // others when paramsOrdinal is -1. C# lets the call name the parameter, so its arguments need not be the last ones
    private static (SeparatedSyntaxList<ArgumentSyntax> Single, SeparatedSyntaxList<ArgumentSyntax> Expanded)
        SplitExpandedArguments(SeparatedSyntaxList<ArgumentSyntax> arguments, IMethodSymbol callee, int paramsOrdinal)
    {
        var expanded = SyntaxFactory.SeparatedList<ArgumentSyntax>();
        if (paramsOrdinal < 0)
        {
            return (arguments, expanded);
        }

        var single = SyntaxFactory.SeparatedList<ArgumentSyntax>();
        for (var i = 0; i < arguments.Count; i++)
        {
            if (callee.FindParameter(arguments, i)?.Ordinal == paramsOrdinal)
            {
                expanded = expanded.Add(arguments[i]);
            }
            else
            {
                single = single.Add(arguments[i]);
            }
        }

        return (single, expanded);
    }

    // [<the arguments, each visited>]
    private CollectionExpressionSyntax CollectExpandedArguments(SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        var elements = SyntaxFactory.SeparatedList<CollectionElementSyntax>();
        foreach (var argument in arguments)
        {
            var expression = argument.Expression;
            elements = elements.Add(SyntaxFactory.ExpressionElement(Visit(expression) as ExpressionSyntax ?? expression));
        }

        return SyntaxFactory.CollectionExpression(elements);
    }

    // In a stack form, a block barrier or grid barrier becomes the barrier of the managed stack model:
    // global::Kassyi.Curius.Core.ManagedGpuContext.__curius_stack_block_barrier("<place>") or
    // global::Kassyi.Curius.Core.ManagedGpuContext.__curius_stack_grid_barrier("<place>"), the place being that of the
    // call in the user's source; null for any other call
    private InvocationExpressionSyntax? TryRewriteStackBarrier(InvocationExpressionSyntax node)
    {
        if (bodyKind != ManagedBodyKind.StackBody)
        {
            return null;
        }

        string? barrierName = null;
        if (BarrierHelper.IsGridBarrier(node))
        {
            barrierName = CuriusInternalNames.StackModel.GridBarrier;
        }
        else if (semanticModel.GetSymbol(node) is IMethodSymbol method)
        {
            barrierName = SyncIntrinsicClassifier.Classify(method).Kind switch
            {
                SyncIntrinsicKind.BlockBarrier => CuriusInternalNames.StackModel.BlockBarrier,
                SyncIntrinsicKind.GridBarrier when !GpuMacroClassifier.Classify(method).HasBody =>
                    CuriusInternalNames.StackModel.GridBarrier,
                _ => null
            };
        }

        if (barrierName is null)
        {
            return null;
        }

        var place = SourcePlace.Format(semanticModel, node);
        return SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(barrierName),
            SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(
                SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(place)))))
        ).WithTriviaFrom(node);
    }

    // The frame passed to the callee: __curius_ctx.__curius_call_frame_<i> (&__curius_ctx->... in an unsafe context),
    // or ref __curius_ctx.__curius_call_frame_<i> (ref __curius_ctx->...) to the entry of a frame held as an object
    private ArgumentSyntax CreateFrameArgument(string frameIndex, bool throughEntry)
    {
        var frameAccess = SyntaxFactory.MemberAccessExpression(
            _isUnsafe ? SyntaxKind.PointerMemberAccessExpression : SyntaxKind.SimpleMemberAccessExpression,
            SyntaxFactory.IdentifierName(CuriusInternalNames.StateMachine.Context),
            SyntaxFactory.IdentifierName(CuriusInternalNames.SuspendingCall.CallFramePrefix + frameIndex)
        );
        if (throughEntry)
        {
            return SyntaxFactory.Argument(frameAccess).WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.RefKeyword));
        }

        return SyntaxFactory.Argument(_isUnsafe
            ? SyntaxFactory.PrefixUnaryExpression(SyntaxKind.AddressOfExpression, frameAccess)
            : frameAccess);
    }

    // <call>(<arguments>, <parameter>: <value>): a caller-info parameter that the call of a method of the user's code,
    // or of a device function of another assembly, omits receives the value that C# computes at the user's call site
    // (#946). Left to C#, the generated file would be the site, and a managed version does not keep the attribute.
    // Calls of other methods (the runtime's, which the rewriter may map to other members) and SharedMemory<T>, whose
    // site key replaces its caller information, are left as they are
    private SyntaxNode? AddCallerInfoArguments(SyntaxNode node, SyntaxNode? visited)
    {
        if (visited is not (InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax) ||
            semanticModel.GetSymbol(node) is not IMethodSymbol method ||
            ManagedCallForms.CreateCallerInfoArguments(method, node, semanticModel) is not { Length: > 0 } added)
        {
            return visited;
        }

        return visited switch
        {
            InvocationExpressionSyntax call => call.AddArgumentListArguments([.. added]),
            BaseObjectCreationExpressionSyntax creation => creation.WithArgumentList(
                (creation.ArgumentList ?? SyntaxFactory.ArgumentList()).AddArguments([.. added])),
            _ => visited
        };
    }

    private static InvocationExpressionSyntax RewriteSequentialSum(InvocationExpressionSyntax call) =>
        call.Expression switch
        {
            QualifiedNameSyntax qualified =>
                call.WithExpression(qualified.WithRight(WithSequentialSumName(qualified.Right))),
            MemberAccessExpressionSyntax access =>
                call.WithExpression(access.WithName(WithSequentialSumName(access.Name))),
            SimpleNameSyntax simple =>
                call.WithExpression(WithSequentialSumName(simple)),
            _ => call
        };

    private static SimpleNameSyntax WithSequentialSumName(SimpleNameSyntax name)
    {
        var identifier = SyntaxFactory.Identifier("SumSequential").WithTriviaFrom(name.Identifier);
        return name is GenericNameSyntax generic
            ? generic.WithIdentifier(identifier)
            : SyntaxFactory.IdentifierName(identifier).WithTriviaFrom(name);
    }
}
