using Kassyi.Curius.Compiler.Transpiler.Managed;

namespace Kassyi.Curius.Compiler.Transpiler.Frames;

/// <summary>
/// Decides which array values of a native state machine keep their elements in the frame
/// (<see cref="FrameSlotKind.StackStorage"/>).
/// </summary>
/// <remarks>
/// <para>
/// [WHY] The elements of a collection expression, a <c>stackalloc</c> or an array creation are a C++ array that the
/// state function declares before the statement that fills them. That array is a local of one call of the state
/// function: it ends when the thread suspends, and the next state reads whatever the stack holds there, which is the
/// array of the last thread that ran the first state. C# keeps the array as long as something refers to it, so every
/// array value of a state machine body that C# would hold across a split point has its elements in the frame, which
/// lives as long as the thread. Which values are read in a later state is not decided here: every value of the body
/// that needs a storage gets a slot, as every hoisted local does.
/// </para>
/// <para>
/// The body of a local function or of a lambda with a block is not part of it: it runs to its end within one state, and
/// its statements declare their own storage. The initialization of a resume local (<see cref="ResumeLocals"/>) is not
/// one either: the storage of a <c>Span&lt;T&gt;</c> or pointer local is declared before the state switch and its
/// initializer is written element by element, so the value itself is never emitted.
/// </para>
/// </remarks>
internal static class StackStorageSlots
{
    /// <summary>
    /// The slots of the array values of <paramref name="body"/> that need a storage, in the order of the source, one per
    /// place of the source (<see cref="StackStorageKey"/>).
    /// </summary>
    /// <param name="body">The lowered body of the state machine, before <see cref="ResumeLocalEmitter.Separate"/>.</param>
    /// <param name="model">The semantic model of the method.</param>
    /// <param name="resumeLocals">The kind of each hoisted local that the state function declares again on every resume.</param>
    public static ImmutableArray<FrameSlot> Create(BlockSyntax body, SemanticModel model,
        Dictionary<DeclarationKey, ResumeLocalKind> resumeLocals)
    {
        var slots = ImmutableArray.CreateBuilder<FrameSlot>();
        var keys = new HashSet<StackStorageKey>();
        foreach (var node in body.DescendantNodes(static n => !IsNestedBody(n)))
        {
            if (!StackArrayClassifier.NeedsStorage(node, model) ||
                IsResumeLocalInitialization(node, model, resumeLocals) ||
                !StackArrayClassifier.TryClassify(node, model, out var allocation, out _, out _) ||
                allocation.Length == 0 ||
                !StackStorageKey.TryCreate(node, model.Compilation, out var key) ||
                !keys.Add(key))
            {
                continue;
            }

            slots.Add(new FrameSlot(
                FrameSlotKind.StackStorage,
                allocation.ElementType,
                StackAllocEmitter.StorageName(slots.Count + 1),
                allocation.ElementType,
                allocation.Length,
                UnsupportedLocation: null,
                Managed: null,
                key));
        }

        return slots.ToImmutable();
    }

    /// <summary>
    /// Whether <paramref name="node"/> is a local function, or a lambda or anonymous method with a block: a body that runs
    /// within one state and declares its own storage.
    /// </summary>
    public static bool IsNestedBody(SyntaxNode node) =>
        node is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax { Block: not null };

    /// <summary>Whether <paramref name="node"/> lies in a body that <see cref="IsNestedBody"/> names.</summary>
    public static bool IsInNestedBody(SyntaxNode node) =>
        node.Ancestors()
            .AsStackEnumerable()
            .Any(static ancestor => IsNestedBody(ancestor));

    // <statement>: __curius_ctx-><local> = <node>;  where the local is declared again on every resume and the rewrite takes
    // the statement out (ContextLocalRewriter.VisitExpressionStatement)
    private static bool IsResumeLocalInitialization(SyntaxNode node, SemanticModel model,
        Dictionary<DeclarationKey, ResumeLocalKind> resumeLocals) =>
        node.Parent is AssignmentExpressionSyntax
        {
            RawKind: (int)SyntaxKind.SimpleAssignmentExpression,
            Left: MemberAccessExpressionSyntax target,
            Parent: ExpressionStatementSyntax { Parent: BlockSyntax or SwitchSectionSyntax }
        } assignment &&
        assignment.Right == node &&
        ContextLocalRewriter.IsContextPointerAccess(target) &&
        LoweringIdentity.ForDeclaration(target.Name, model) is { Symbol: not null } key &&
        resumeLocals.TryGetValue(key, out var kind) &&
        kind is ResumeLocalKind.StackAlloc or ResumeLocalKind.Unsupported;
}
