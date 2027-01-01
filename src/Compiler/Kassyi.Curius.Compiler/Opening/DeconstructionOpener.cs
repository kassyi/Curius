using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Kassyi.Curius.Compiler.Opening;

/// <summary>
/// Writes one deconstructing assignment that <see cref="DeconstructionScope"/> takes as plain statements, in the order of
/// the C# standard (12.23.3.1): the locations of the targets from left to right, the values, the stores. An element of a
/// tuple literal is converted before the next element is computed (10.2.13 makes the literal <c>((T1)e1, (T2)e2)</c>); the
/// elements of any other tuple are converted once the tuple is there.
/// </summary>
/// <remarks>
/// <c>(a[i], x) = (p, F());</c> becomes
/// <code>
/// var openedArray0 = a; var openedIndex1 = i;
/// ref readonly int openedCheck2 = ref openedArray0[openedIndex1]; // the null and range check of the element
/// int openedValue3 = p; int openedValue4 = F();
/// openedArray0[openedIndex1] = openedValue3; x = openedValue4;
/// </code>
/// The statements keep the order because C# runs them in the order they are written; nothing here decides whether two
/// parts interfere.
/// </remarks>
internal sealed class DeconstructionOpener(SemanticModel model, OpenedNames names, int edit)
{
    private readonly ImmutableArray<Step>.Builder _locations = ImmutableArray.CreateBuilder<Step>();
    private readonly ImmutableArray<Step>.Builder _values = ImmutableArray.CreateBuilder<Step>();
    private readonly ImmutableArray<Step>.Builder _stores = ImmutableArray.CreateBuilder<Step>();

    // A statement, and the part of the source that it runs, whose line it keeps; null when it runs none
    private readonly record struct Step(StatementSyntax Written, SyntaxNode? At = null);

    // Where a value goes: to a location that is selected already, to a new variable (Name), or nowhere (At is null)
    private readonly record struct Target(ExpressionSyntax? Location, SyntaxToken Name, ITypeSymbol? Type, SyntaxNode? At);

    /// <summary>The statements that replace the statement of <paramref name="node"/>.</summary>
    public ImmutableArray<StatementSyntax> Open(AssignmentExpressionSyntax node)
    {
        // DeconstructionScope takes an assignment only as a statement of its own
        var statement = (ExpressionStatementSyntax)(node.Parent ?? throw Unlisted(node));
        AddValues(GetTargets(node.Left), node.Right);
        var opened = ImmutableArray.CreateBuilder<Step>();
        opened.AddRange(_locations);
        opened.AddRange(_values);
        opened.AddRange(_stores);
        if (opened.Count == 0)
        {
            // Every target is a discard and every value a constant
            opened.Add(new Step(Block()));
        }

        return PutInPlace(statement, opened);
    }

    // The scope and this class disagree about the list
    private static InvalidOperationException Unlisted(SyntaxNode node) =>
        new($"a deconstruction on the list was not opened: {node.Kind()}");

    private ImmutableArray<Target> GetTargets(ExpressionSyntax left)
    {
        var targets = ImmutableArray.CreateBuilder<Target>();
        switch (left)
        {
            case DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax declared }:
                foreach (var variable in declared.Variables)
                {
                    targets.Add(GetDeclared(variable));
                }

                return targets.ToImmutable();
            case TupleExpressionSyntax tuple:
                foreach (var argument in tuple.Arguments)
                {
                    targets.Add(GetTarget(argument.Expression));
                }

                return targets.ToImmutable();
            default:
                throw Unlisted(left);
        }
    }

    private Target GetDeclared(VariableDesignationSyntax designation) => designation switch
    {
        DiscardDesignationSyntax => default,
        SingleVariableDesignationSyntax variable when model.GetDeclaredSymbol(variable) is ILocalSymbol local =>
            new Target(null, variable.Identifier, local.Type, variable),
        _ => throw Unlisted(designation)
    };

    private Target GetTarget(ExpressionSyntax e) => e switch
    {
        DeclarationExpressionSyntax declaration => GetDeclared(declaration.Designation),
        _ when model.GetSymbolInfo(e).Symbol is IDiscardSymbol => default,
        IdentifierNameSyntax or MemberAccessExpressionSyntax => new Target(CopyOnOneLine(e), default, GetTypeOf(e), e),
        ElementAccessExpressionSyntax element => new Target(SelectElement(element), default, GetTypeOf(e), e),
        _ => throw Unlisted(e)
    };

    // The array and the indices as they are now, and the null and range check of the element
    private ExpressionSyntax SelectElement(ElementAccessExpressionSyntax element)
    {
        var array = ReadNow(element.Expression, "Array");
        var indices = ImmutableArray.CreateBuilder<ArgumentSyntax>();
        foreach (var argument in element.ArgumentList.Arguments)
        {
            // A constant stays, for the rules that ask for one
            var index = argument.Expression;
            indices.Add(Argument(model.GetConstantValue(index).HasValue
                ? ReadConstant(index, _locations)
                : Mark(index, ReadNow(index, "Index"))));
        }

        var selected = Mark(element,
            ElementAccessExpression(array, BracketedArgumentList(SeparatedList(indices))));
        _locations.Add(new Step(Declare(
            RefType(Keyword(SyntaxKind.RefKeyword), Keyword(SyntaxKind.ReadOnlyKeyword), Name(GetTypeOf(element))),
            Identifier(names.Next("Check")),
            RefExpression(Keyword(SyntaxKind.RefKeyword), selected))));
        return selected;
    }

    private ExpressionSyntax ReadNow(ExpressionSyntax e, string role)
    {
        var name = names.Next(role);
        _locations.Add(new Step(Declare(IdentifierName("var"), Identifier(name), Copy(e)), e));
        return IdentifierName(name);
    }

    // A constant is written where it is used. One with a line break in a string becomes a constant variable on its own
    // lines: it is a constant for the rules and the conversions all the same
    private ExpressionSyntax ReadConstant(ExpressionSyntax e, ImmutableArray<Step>.Builder steps)
    {
        var copy = CopyOnOneLine(e);
        if (CountLineBreaks(copy.GetText()) == 0)
        {
            return copy;
        }

        var name = names.Next("Constant");
        steps.Add(new Step(Declare(Name(GetTypeOf(e)), Identifier(name), Copy(e),
            TokenList(Keyword(SyntaxKind.ConstKeyword))), e));
        return Mark(e, IdentifierName(name));
    }

    private void AddValues(ImmutableArray<Target> targets, ExpressionSyntax right)
    {
        if (right is TupleExpressionSyntax tuple)
        {
            for (var i = 0; i < targets.Length; i++)
            {
                AddValue(targets[i], tuple.Arguments[i].Expression);
            }

            return;
        }

        right = WithoutParentheses(right);
        if (GetTypeOf(right) is not INamedTypeSymbol { IsTupleType: true } type)
        {
            throw Unlisted(right);
        }

        var name = names.Next("Value");
        _values.Add(new Step(Declare(IdentifierName("var"), Identifier(name), Copy(right)), right));
        for (var i = 0; i < targets.Length; i++)
        {
            var item = MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, IdentifierName(name),
                IdentifierName($"Item{i + 1}"));
            ConvertAndStore(targets[i], item, type.TupleElements[i].Type, right);
        }
    }

    private void AddValue(in Target target, ExpressionSyntax value)
    {
        value = WithoutParentheses(value);
        if (model.GetConstantValue(value).HasValue)
        {
            // A constant has no order, and it converts only as the constant it is (byte x = 1)
            Store(target, ReadConstant(value, _values));
            return;
        }

        var type = GetTypeOf(value);
        var name = names.Next("Value");
        _values.Add(new Step(Declare(Name(type), Identifier(name), Copy(value)), value));
        ConvertAndStore(target, IdentifierName(name), type, value);
    }

    private void ConvertAndStore(in Target target, ExpressionSyntax value, ITypeSymbol from, ExpressionSyntax written)
    {
        if (target.Type is { } to && !((CSharpCompilation)model.Compilation).ClassifyConversion(from, to).IsIdentity)
        {
            var name = names.Next("Converted");
            _values.Add(new Step(Declare(Name(to), Identifier(name), Mark(written, value))));
            value = IdentifierName(name);
        }

        Store(target, value);
    }

    private void Store(in Target target, ExpressionSyntax value)
    {
        if (target is not { At: { } at, Type: { } type })
        {
            return;
        }

        _stores.Add(new Step(Mark(at, target.Location is { } location
            ? ExpressionStatement(AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, location, EqualsSign,
                value))
            : Declare(Name(type), target.Name, value))));
    }

    private ITypeSymbol GetTypeOf(ExpressionSyntax e) => model.GetTypeInfo(e).Type ?? throw Unlisted(e);

    private static ExpressionSyntax WithoutParentheses(ExpressionSyntax e)
    {
        while (e is ParenthesizedExpressionSyntax inner)
        {
            e = inner.Expression;
        }

        return e;
    }

    // <written> stands for <at> in the source: a report about it goes there
    private T Mark<T>(SyntaxNode at, T written) where T : SyntaxNode =>
        written.WithAdditionalAnnotations(OpenedOrigins.CreatePiece(edit, at.Span));

    private ExpressionSyntax Copy(ExpressionSyntax e) => Mark(e, e.WithoutTrivia());

    // A name or a constant is written where it is used, behind its line or twice, so it must not bring line breaks along
    private ExpressionSyntax CopyOnOneLine(ExpressionSyntax e)
    {
        var copy = e.WithoutTrivia();
        return Mark(e, CountLineBreaks(copy.GetText()) == 0
            ? copy
            : copy.ReplaceTrivia(copy.DescendantTrivia(), static (_, _) => Space));
    }

    private static SyntaxToken Keyword(SyntaxKind kind) => Token(default, kind, TriviaList(Space));

    private static SyntaxToken EqualsSign =>
        Token(TriviaList(Space), SyntaxKind.EqualsToken, TriviaList(Space));

    private static TypeSyntax Name(ITypeSymbol type) =>
        ParseTypeName(type.SpecialType.GetCsharpKeyword() ?? type.GetFullyQualifiedCsharpName());

    private static StatementSyntax Declare(TypeSyntax type, SyntaxToken name, ExpressionSyntax value,
        SyntaxTokenList modifiers = default) =>
        LocalDeclarationStatement(modifiers, VariableDeclaration(type.WithTrailingTrivia(Space), SingletonSeparatedList(
            VariableDeclarator(name.WithoutTrivia(), null, EqualsValueClause(EqualsSign, value)))));

    // The statements between the trivia of the one they replace, each part of the source on its own line (a call can
    // ask for it: [CallerLineNumber]), and with as many lines, so that what follows stays on its line
    private ImmutableArray<StatementSyntax> PutInPlace(StatementSyntax old, ImmutableArray<Step>.Builder steps)
    {
        var lines = model.SyntaxTree.GetText().Lines;
        var line = lines.IndexOf(old.SpanStart);
        var opened = ImmutableArray.CreateBuilder<StatementSyntax>(steps.Count);
        foreach (var step in steps)
        {
            // The locations and then the values are in the order of the source, so a line is never one further up
            var statement = WithoutDirectives(step.Written);
            var skipped = step.At is { } at ? lines.IndexOf(at.SpanStart) - line : 0;
            line += skipped + CountLineBreaks(statement.GetText());
            opened.Add(statement.WithLeadingTrivia(BreakLines(skipped)).WithTrailingTrivia(Space));
        }

        var last = opened.Count - 1;
        var token = opened[last].GetLastToken();
        opened[last] = opened[last].ReplaceToken(token, token.WithLeadingTrivia(
            BreakLines(lines.IndexOf(old.Span.End) - line).AddRange(token.LeadingTrivia)));
        opened[0] = opened[0].WithLeadingTrivia(old.GetLeadingTrivia().AddRange(opened[0].GetLeadingTrivia()));
        opened[last] = opened[last].WithTrailingTrivia(old.GetTrailingTrivia());
        for (var i = 0; i < opened.Count; i++)
        {
            opened[i] = opened[i].WithAdditionalAnnotations(OpenedOrigins.CreateEdit(edit, old.Span));
        }

        return opened.ToImmutable();
    }

    private static SyntaxTriviaList BreakLines(int count) => count switch
    {
        0 => default,
        > 0 => TriviaList(EndOfLine(new string('\n', count))),
        _ => throw new InvalidOperationException("an opened statement is behind its line")
    };

    // Counted in the text: a comment or a string can hold line breaks too
    private static int CountLineBreaks(SourceText text) => text.Lines.Count - 1;

    // A directive inside the old statement is one of #if (DeconstructionScope), which has done its work: the parser has
    // read it, and left out what it leaves out. Its lines stay
    private static StatementSyntax WithoutDirectives(StatementSyntax statement)
    {
        var dropped = ImmutableArray.CreateBuilder<SyntaxTrivia>();
        foreach (var trivia in statement.DescendantTrivia())
        {
            if (trivia.IsDirective || trivia.IsKind(SyntaxKind.DisabledTextTrivia))
            {
                dropped.Add(trivia);
            }
        }

        return dropped.Count == 0
            ? statement
            : statement.ReplaceTrivia(dropped, static (trivia, _) =>
                CountLineBreaks(SourceText.From(trivia.ToFullString())) is > 0 and var count
                    ? EndOfLine(new string('\n', count))
                    : default);
    }
}
