namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// The two halves of a warp collective in the CPU state machine (<see cref="StateMachineLowerer"/>): the publish of the
/// lane's value before the state ends, and the read of the values of that instance in the next state.
/// </summary>
internal static class WarpShuffleSyntax
{
    // __curius_warp_publish(__curius_root, __curius_ctx, <site>, <mask or 0>, <val or 0>, "<name>", "<place>",
    //     <number of keys of the callers>, <pass counters of the loops around the call>...);
    // Warp.ActiveMask() publishes the mask 0: it waits for no lane, and goes on in the next round
    internal static ExpressionStatementSyntax CreatePublish(InvocationExpressionSyntax shuffle,
        WarpShuffleShape shape, int site, string place, ExpressionSyntax keyBase,
        ImmutableArray<ExpressionSyntax> keys)
    {
        var value = shape.HasValue
            ? GetShuffleArgument(shuffle, WarpShuffleShape.ShuffleValuePosition)
            : SyntaxFactory.Argument(IntegerLiteral(0));
        var mask = shape.HasMask
            ? GetMaskArgument(shuffle)
            : SyntaxFactory.Argument(IntegerLiteral(0));
        var arguments = SyntaxFactory.SeparatedList<ArgumentSyntax>()
            .Add(SyntaxFactory.Argument(SyntaxFactory.IdentifierName(CuriusInternalNames.SuspendingCall.Root)))
            .Add(SyntaxFactory.Argument(SyntaxFactory.IdentifierName(CuriusInternalNames.StateMachine.Context)))
            .Add(SyntaxFactory.Argument(IntegerLiteral(site)))
            .Add(mask)
            .Add(value)
            .Add(SyntaxFactory.Argument(StringLiteral(shape.DisplayName)))
            .Add(SyntaxFactory.Argument(StringLiteral(place)))
            .Add(SyntaxFactory.Argument(keyBase));
        foreach (var key in keys)
        {
            arguments = arguments.Add(SyntaxFactory.Argument(key));
        }

        return SyntaxFactory.ExpressionStatement(
            SyntaxFactory.InvocationExpression(
                SyntaxFactory.IdentifierName(CuriusInternalNames.Prelude.WarpPublish),
                SyntaxFactory.ArgumentList(arguments)
            )
        );
    }

    // __curius_warp_call_keys(__curius_root, <number of keys of the callers>, <pass counters>...);
    internal static ExpressionStatementSyntax CreateCallKeys(ExpressionSyntax keyBase,
        ImmutableArray<ExpressionSyntax> keys)
    {
        var arguments = SyntaxFactory.SeparatedList<ArgumentSyntax>()
            .Add(SyntaxFactory.Argument(SyntaxFactory.IdentifierName(CuriusInternalNames.SuspendingCall.Root)))
            .Add(SyntaxFactory.Argument(keyBase));
        foreach (var key in keys)
        {
            arguments = arguments.Add(SyntaxFactory.Argument(key));
        }

        return SyntaxFactory.ExpressionStatement(
            SyntaxFactory.InvocationExpression(
                SyntaxFactory.IdentifierName(CuriusInternalNames.Prelude.WarpCallKeys),
                SyntaxFactory.ArgumentList(arguments)
            )
        );
    }

    // uint __curius_key_base = __curius_warp_call_base(__curius_root);
    internal static StatementSyntax CreateKeyBaseDeclaration() =>
        SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(
                SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.UIntKeyword)),
                SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.VariableDeclarator(SyntaxFactory.Identifier(CuriusInternalNames.Lowering.WarpKeyBase))
                        .WithInitializer(SyntaxFactory.EqualsValueClause(
                            SyntaxFactory.InvocationExpression(
                                SyntaxFactory.IdentifierName(CuriusInternalNames.Prelude.WarpCallBase),
                                SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(
                                    SyntaxFactory.Argument(
                                        SyntaxFactory.IdentifierName(CuriusInternalNames.SuspendingCall.Root))))))))
            )
        ).NormalizeWhitespace();

    // 0u, the number of keys of the callers of a kernel
    internal static ExpressionSyntax NoKeyBase() =>
        SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(0u));

    private static LiteralExpressionSyntax IntegerLiteral(int value) =>
        SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(value));

    private static LiteralExpressionSyntax StringLiteral(string value) =>
        SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(value));

    // The mask of the call; Gpu.SyncWarp() without one names every lane, as its default value does
    private static ArgumentSyntax GetMaskArgument(InvocationExpressionSyntax shuffle) =>
        TryGetShuffleArgument(shuffle, WarpShuffleShape.ShuffleMaskPosition, out var mask)
            ? mask
            : SyntaxFactory.Argument(
                SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression,
                    SyntaxFactory.Literal("0xFFFFFFFFu", 0xFFFFFFFFu))
            );

    // stmt with the shuffle replaced by the read of the values that the lanes published for this instance of the call
    internal static StatementSyntax RewriteRead(StatementSyntax stmt, InvocationExpressionSyntax barrierInv,
        WarpShuffleShape shape, int site, string place)
    {
        // The root context owns the published values of the lane, also when the call is in a device function; the frame
        // gives the path of this instance, and the lane's own last record the rest of it
        var newArgs = SyntaxFactory.SeparatedList<ArgumentSyntax>()
            .Add(SyntaxFactory.Argument(SyntaxFactory.IdentifierName(CuriusInternalNames.SuspendingCall.Root)))
            .Add(SyntaxFactory.Argument(SyntaxFactory.IdentifierName(CuriusInternalNames.StateMachine.Context)))
            .Add(SyntaxFactory.Argument(IntegerLiteral(site)));
        if (shape.HasMask)
        {
            newArgs = newArgs.Add(GetMaskArgument(barrierInv));
        }

        if (shape.HasValue)
        {
            // Pass val for type inference
            newArgs = newArgs.Add(GetShuffleArgument(barrierInv, WarpShuffleShape.ShuffleValuePosition));
        }

        if (shape.HasLane || shape.PredicateArgument is not null)
        {
            // For shuffles, this is srcLane/delta/mask; for MatchAll, this is pred (the out predicate argument)
            newArgs = newArgs.Add(GetShuffleArgument(barrierInv, WarpShuffleShape.ShuffleLanePosition));
        }

        if (shape.HasWidth)
        {
            // The width is always passed, so that the place of the shuffle can follow it; 32 is the default of every
            // shuffle
            newArgs = newArgs.Add(
                TryGetShuffleArgument(barrierInv, WarpShuffleShape.ShuffleWidthPosition, out var width)
                    ? width
                    : SyntaxFactory.Argument(IntegerLiteral(32))
            );
        }

        newArgs = newArgs.Add(SyntaxFactory.Argument(StringLiteral(place)));

        // __curius_warp_shuffle_read_<kind>(__curius_root, __curius_ctx, <site>, mask, val, delta, width,
        //     "<file>(<line>,<column>)")
        var rewrittenInv = SyntaxFactory.InvocationExpression(
            SyntaxFactory.IdentifierName(shape.ReadFunction),
            SyntaxFactory.ArgumentList(newArgs)
        );

        return stmt.ReplaceNode(barrierInv, rewrittenInv);
    }

    // The argument of a shuffle for the parameter at position, which the call compiled with (so it is there)
    private static ArgumentSyntax GetShuffleArgument(InvocationExpressionSyntax shuffle, int position) =>
        TryGetShuffleArgument(shuffle, position, out var argument)
            ? argument
            : throw new InvalidOperationException($"A warp shuffle without the argument at position {position}");

    // The argument of a shuffle for the parameter at position, without its name: a named argument may stand anywhere
    // (Warp.ShuffleSync(m, v, width: 8, srcLane: 3)), and the read functions take the arguments by position
    private static bool TryGetShuffleArgument(
        InvocationExpressionSyntax shuffle,
        int position,
        [NotNullWhen(true)] out ArgumentSyntax? argument)
    {
        var arguments = shuffle.ArgumentList.Arguments;
        for (var i = 0; i < arguments.Count; i++)
        {
            var target = arguments[i].NameColon?.Name.Identifier.ValueText switch
            {
                null => i,
                WarpShuffleShape.ShuffleMaskParameter => WarpShuffleShape.ShuffleMaskPosition,
                WarpShuffleShape.ShuffleValueParameter or WarpShuffleShape.MatchValueParameter or
                    WarpShuffleShape.VotePredicateParameter or WarpShuffleShape.ReduceValueParameter =>
                    WarpShuffleShape.ShuffleValuePosition,
                WarpShuffleShape.ShuffleWidthParameter => WarpShuffleShape.ShuffleWidthPosition,
                _ => WarpShuffleShape.ShuffleLanePosition
            };
            if (target == position)
            {
                argument = arguments[i].WithNameColon(null);
                return true;
            }
        }

        argument = null;
        return false;
    }
}
