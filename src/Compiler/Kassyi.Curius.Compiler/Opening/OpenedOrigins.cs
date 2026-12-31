namespace Kassyi.Curius.Compiler.Opening;

/// <summary>
/// Takes places between a tree of the user and its opened copy (<see cref="OpenedSources"/>): every diagnostic and every
/// place in an error message is one of the user's source.
/// </summary>
internal static class OpenedOrigins
{
    private const string EditKind = "Curius.Opened.Edit";
    private const string PieceKind = "Curius.Opened.Piece";

    private static readonly ConditionalWeakTable<SyntaxTree, Origin> s_origins = new();

    // The statements at Opened stand for the one at User; a piece is a part of them that stands for a part of it
    private readonly record struct Piece(TextSpan Opened, TextSpan User);

    private sealed record Edit(TextSpan Opened, TextSpan User, ImmutableArray<Piece> Pieces)
    {
        public int Growth => Opened.Length - User.Length;
    }

    private sealed record Origin(SyntaxTree User, ImmutableArray<Edit> Edits);

    /// <summary>
    /// Marks a statement that belongs to the opened form of the statement number <paramref name="edit"/>, which is at
    /// <paramref name="user"/>.
    /// </summary>
    public static SyntaxAnnotation CreateEdit(int edit, TextSpan user) => Create(EditKind, edit, user);

    /// <summary>
    /// Marks a node of the opened form of the statement number <paramref name="edit"/> that stands for
    /// <paramref name="user"/>, a part of that statement.
    /// </summary>
    public static SyntaxAnnotation CreatePiece(int edit, TextSpan user) =>
        Create(PieceKind, edit, user);

    /// <summary>
    /// Records that <paramref name="opened"/> was made from <paramref name="user"/> by opening the statements at
    /// <paramref name="statements"/>, in the order of the source.
    /// </summary>
    public static void Register(SyntaxTree opened, SyntaxTree user, ImmutableArray<TextSpan> statements)
    {
        var root = opened.GetRoot();
        var ends = new int?[statements.Length];
        foreach (var node in root.GetAnnotatedNodes(EditKind))
        {
            foreach (var annotation in node.GetAnnotations(EditKind))
            {
                var (edit, _) = Read(annotation);
                ends[edit] = Math.Max(ends[edit] ?? 0, node.Span.End);
            }
        }

        var pieces = new ImmutableArray<Piece>.Builder[statements.Length];
        for (var i = 0; i < pieces.Length; i++)
        {
            pieces[i] = ImmutableArray.CreateBuilder<Piece>();
        }

        foreach (var node in root.GetAnnotatedNodes(PieceKind))
        {
            foreach (var annotation in node.GetAnnotations(PieceKind))
            {
                var (edit, part) = Read(annotation);
                pieces[edit].Add(new Piece(node.Span, part));
            }
        }

        var edits = ImmutableArray.CreateBuilder<Edit>(statements.Length);
        var moved = 0;
        for (var i = 0; i < ends.Length; i++)
        {
            // From the place of the old statement, not from the first token: line breaks can come before it
            var span = TextSpan.FromBounds(statements[i].Start + moved,
                ends[i] ?? throw new InvalidOperationException("an opened statement was lost"));
            var edit = new Edit(span, statements[i], pieces[i].ToImmutable());
            edits.Add(edit);
            moved += edit.Growth;
        }

        s_origins.Add(opened, new Origin(user, edits.MoveToImmutable()));
    }

    /// <summary>The tree of the user that <paramref name="tree"/> was made from, or the tree itself.</summary>
    public static SyntaxTree GetUserTree(SyntaxTree tree) =>
        s_origins.TryGetValue(tree, out var origin) ? origin.User : tree;

    /// <summary>
    /// The place in the source of the user for <paramref name="location"/>. A location that is there already is returned
    /// as it is.
    /// </summary>
    public static Location ToUser(Location location) =>
        location.SourceTree is { } tree && s_origins.TryGetValue(tree, out var origin)
            ? Location.Create(origin.User, ToUser(origin.Edits, location.SourceSpan))
            : location;

    /// <summary>
    /// Where <paramref name="position"/>, a position outside the opened statements of the tree of the user, is in
    /// <paramref name="opened"/>.
    /// </summary>
    public static int ToOpened(SyntaxTree opened, int position)
    {
        if (!s_origins.TryGetValue(opened, out var origin))
        {
            return position;
        }

        var moved = position;
        foreach (var edit in origin.Edits)
        {
            if (edit.User.End <= position)
            {
                moved += edit.Growth;
            }
        }

        return moved;
    }

    // The form of the original-span annotation, with the number of the statement in the place of the tree
    private static SyntaxAnnotation Create(string kind, int edit, TextSpan user) =>
        new(kind, FormattableString.Invariant($"{user.Start},{user.Length},{edit}"));

    private static (int Edit, TextSpan User) Read(SyntaxAnnotation annotation) =>
        LoweringAnnotations.TryParseOriginalSpanData(annotation.Data, out var start, out var length, out var edit, out _)
            ? (edit, new TextSpan(start, length))
            : throw new InvalidOperationException($"unreadable annotation: {annotation.Data}");

    private static TextSpan ToUser(ImmutableArray<Edit> edits, TextSpan span)
    {
        foreach (var edit in edits)
        {
            if (edit.Opened.Contains(span))
            {
                return ToUser(edit, span);
            }
        }

        var start = ToUser(edits, span.Start, isEnd: false);
        return TextSpan.FromBounds(start, Math.Max(start, ToUser(edits, span.End, isEnd: true)));
    }

    // Inside an opened statement: the place in the smallest piece around it, or the whole statement
    private static TextSpan ToUser(Edit edit, TextSpan span)
    {
        Piece? smallest = null;
        foreach (var piece in edit.Pieces)
        {
            if (piece.Opened.Contains(span) &&
                (smallest is not { } other || piece.Opened.Length <= other.Opened.Length))
            {
                smallest = piece;
            }
        }

        if (smallest is not { } found)
        {
            return edit.User;
        }

        // A copied text keeps the place inside it; a written one stands for the whole part
        return found.Opened.Length == found.User.Length
            ? new TextSpan(found.User.Start + span.Start - found.Opened.Start, span.Length)
            : found.User;
    }

    private static int ToUser(ImmutableArray<Edit> edits, int position, bool isEnd)
    {
        var moved = position;
        foreach (var edit in edits)
        {
            if (edit.Opened.End <= position)
            {
                moved -= edit.Growth;
            }
            else if (edit.Opened.Start < position)
            {
                return isEnd ? edit.User.End : edit.User.Start;
            }
        }

        return moved;
    }
}
