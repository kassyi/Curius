using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Where the CPU state machine keeps the <c>stackalloc</c> block (or the elements of a collection expression) that a
/// local of a kernel or device function is declared with.
/// </summary>
/// <param name="InState">
/// The pointer locals whose block no state after a split reads: the block is declared again on every resume.
/// </param>
/// <param name="Escaping">
/// The pointer and span locals whose address may be stored somewhere else. C# keeps a block until the method returns,
/// so a copy of the address may be read after the scope of the local and after any split.
/// </param>
/// <remarks>
/// [WHY] A state machine returns at every barrier, so memory on the stack of the state function is gone after it, while
/// the frame lives as long as the thread. A block goes to the frame unless every use of its local is shown not to need
/// that, so no analysis has to follow the copies of an address. A block that only its own state reads stays on the
/// stack: the threads of a block run one after another and then share the same cache lines.
/// </remarks>
internal sealed record StackBlockPlan(HashSet<ISymbol> InState, HashSet<ISymbol> Escaping)
{
    /// <summary>The plan of a body without such locals, or of one that cannot be analyzed: every pointer's block is in the
    /// frame.</summary>
    public static StackBlockPlan Empty { get; } = new([], []);

    /// <summary>
    /// The <c>ref struct</c> locals whose address may be held (<see cref="AddressExposure.FindLocals"/>) and whose memory
    /// the frame keeps (<see cref="FrameRefStructs.TryGetStorage"/>), instead of declaring them again on every resume.
    /// </summary>
    public HashSet<ISymbol> RefStructs { get; private init; } = [];

    /// <summary>The plan of <paramref name="body"/>, the block or expression body of a method declaration.</summary>
    /// <param name="body">The body as the user wrote it.</param>
    /// <param name="semanticModel">The semantic model of the tree that declares the method.</param>
    /// <param name="exposed">The locals of the body whose address may be held (<see cref="AddressExposure.FindLocals"/>).</param>
    public static StackBlockPlan Create(SyntaxNode body, SemanticModel? semanticModel, HashSet<ISymbol> exposed)
    {
        // Without a pointer in the method nothing can hold an address across a split
        if (semanticModel == null || semanticModel.SyntaxTree != body.SyntaxTree ||
            body.Parent is not MethodDeclarationSyntax method ||
            semanticModel.GetDeclaredSymbol<IMethodSymbol>(method) is not { } symbol ||
            !ManagedStateMachineAvailability.NeedsUnsafe(symbol, method))
        {
            return Empty;
        }

        // [WHY] Only a method that needs unsafe code can hold a pointer, and only its frame is an unsafe struct that can
        // keep the bytes of a ref struct (the launcher decides that by the same question)
        var refStructs = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        exposed
            .AsStackEnumerable()
            .Where(static local => local is ILocalSymbol { Type.IsRefLikeType: true })
            .AddTo(refStructs);
        var blocks = CollectBlocks(body, semanticModel);
        if (blocks.Count == 0)
        {
            return refStructs.Count == 0 ? Empty : new StackBlockPlan([], []) { RefStructs = refStructs };
        }

        var escaping = FindEscaping(body, semanticModel, blocks);
        return new StackBlockPlan(FindInState(method, semanticModel, blocks, escaping), escaping)
        {
            RefStructs = refStructs
        };
    }

    // T* p = stackalloc T[n];  Span<T> s = stackalloc T[n];  Span<T> s = [a, b];
    private static HashSet<ISymbol> CollectBlocks(SyntaxNode body, SemanticModel model)
    {
        var blocks = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var node in body.DescendantNodes())
        {
            if (node is VariableDeclaratorSyntax { Initializer.Value: { } value } declarator &&
                (value is CollectionExpressionSyntax || ResumeLocals.ContainsStackAlloc(value)) &&
                model.GetDeclaredSymbol<ILocalSymbol>(declarator) is { } local &&
                (local.Type is IPointerTypeSymbol || local.Type.IsRefLikeType))
            {
                blocks.Add(local);
            }
        }

        return blocks;
    }

    private static HashSet<ISymbol> FindEscaping(SyntaxNode body, SemanticModel model, HashSet<ISymbol> blocks)
    {
        var escaping = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var node in body.DescendantNodes())
        {
            if (node is IdentifierNameSyntax reference &&
                model.GetSymbol(reference) is ILocalSymbol local &&
                blocks.Contains(local) &&
                (!IsElementValue(reference, model) || IsInNestedFunction(reference, body)))
            {
                escaping.Add(local);
            }
        }

        return escaping;
    }

    // The pointer locals that do not escape and that no path reads after a split; none when the body has no liveness
    private static HashSet<ISymbol> FindInState(MethodDeclarationSyntax method, SemanticModel model,
        HashSet<ISymbol> blocks, HashSet<ISymbol> escaping)
    {
        var inState = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var candidates = ImmutableArray.CreateBuilder<ISymbol>();
        blocks
            .AsStackEnumerable()
            .Where(escaping, static (block, escapes) =>
                block is ILocalSymbol { Type: IPointerTypeSymbol } && !escapes.Contains(block))
            .AddTo(candidates);
        if (candidates.Count == 0 ||
            !new MethodFlowGraph(model, method).TryGetLiveness(out var graph, out var liveness))
        {
            return inState;
        }

        var live = CrossBarrierLiveness.FindLiveAcrossSplit(graph, liveness, candidates);
        for (var i = 0; i < live.Length; i++)
        {
            if (!live[i])
            {
                inState.Add(candidates[i]);
            }
        }

        return inState;
    }

    // Whether reference is only the memory of an element that is read or written by value: s[i], *s, *(s + i), *s++,
    // s->Field, s[i].Field, s.Length; or only moves or compares the pointer: s++;  s += 2;  s < end. Every other use (a
    // copy, an argument, &s[i], ref s[i], a fixed buffer or a method of the element, a difference of pointers, which
    // another pointer can turn back into the address) counts as one that keeps the address
    private static bool IsElementValue(IdentifierNameSyntax reference, SemanticModel model)
    {
        var address = FindAddress(reference, model);
        ExpressionSyntax element;
        switch (address.Parent)
        {
            case ElementAccessExpressionSyntax access when access.Expression == address:
                // A range of a span (s[1..]) is a span of the same memory
                if (model.GetTypeSymbol(access) is not { IsRefLikeType: false })
                {
                    return false;
                }

                element = access;
                break;
            case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } dereference:
                element = dereference;
                break;
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression } member
                when AddressExposure.IsPlainField(member, model):
                element = member;
                break;
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } length
                when length.Expression == address:
                return model.GetTypeSymbol(length) is { SpecialType: SpecialType.System_Int32 or SpecialType.System_Boolean };
            case BinaryExpressionSyntax comparison:
                return model.GetTypeSymbol(comparison) is { SpecialType: SpecialType.System_Boolean };
            case AssignmentExpressionSyntax
            {
                RawKind: (int)SyntaxKind.AddAssignmentExpression or (int)SyntaxKind.SubtractAssignmentExpression,
                Parent: ExpressionStatementSyntax or ForStatementSyntax
            } move:
                return move.Left == address;
            case ExpressionStatementSyntax or ForStatementSyntax:
                return true;
            default:
                return false;
        }

        return AddressExposure.IsValueUse(element, model);
    }

    // The outermost expression that is still an address in the block of reference: s++, s + i, (s + i)
    private static ExpressionSyntax FindAddress(IdentifierNameSyntax reference, SemanticModel model)
    {
        ExpressionSyntax address = reference;
        while (true)
        {
            var isAddress = address.Parent switch
            {
                ParenthesizedExpressionSyntax => true,
                PrefixUnaryExpressionSyntax prefix =>
                    prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression,
                PostfixUnaryExpressionSyntax postfix =>
                    postfix.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression,
                BinaryExpressionSyntax offset =>
                    offset.Kind() is SyntaxKind.AddExpression or SyntaxKind.SubtractExpression &&
                    model.GetTypeSymbol(offset) is IPointerTypeSymbol,
                _ => false
            };
            if (!isAddress || address.Parent is not ExpressionSyntax parent)
            {
                return address;
            }

            address = parent;
        }
    }

    // The liveness follows a capture to its calls, but not the address that the function may return
    private static bool IsInNestedFunction(SyntaxNode node, SyntaxNode body)
    {
        for (var ancestor = node.Parent; ancestor != null && ancestor != body; ancestor = ancestor.Parent)
        {
            if (ancestor is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
            {
                return true;
            }
        }

        return false;
    }
}
