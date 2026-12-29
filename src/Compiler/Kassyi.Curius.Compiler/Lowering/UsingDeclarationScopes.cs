namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Rewrites every <c>using</c> declaration of a block into a <c>using</c> statement over the rest of its block, in a
/// body lowered for the CPU: the state machine and the stack models (<see cref="AstLoweringPipeline"/>).
/// </summary>
/// <remarks>
/// <para>
/// [WHY] C# defines a <c>using</c> declaration as the <c>using</c> statement over the rest of its block (Roslyn lowers
/// the same way: <c>LocalRewriter_Block.VisitPossibleUsingDeclaration</c>), and C# forbids a <c>goto</c> across the
/// declaration (CS8648 / CS8649), so no label of the user changes its reachability; the gotos that the reconvergence
/// regions add then target a label after the <c>using</c> statement and never cross a declaration (C#) or enter a
/// <c>try</c> (C++).
/// </para>
/// <para>
/// [WHY] The state machine moves the statements of a branch or loop that holds a split point into the list around it.
/// The scope of a declaration would grow to the end of that list, so its variable would cross the split points after
/// the branch or loop and move into the frame, where nothing disposes it (#3205). The statement keeps the scope.
/// </para>
/// <para>
/// [WHY] The scope of a local function and of a local is the whole block in C#, on both sides of the declaration. On
/// the state machine a function that a statement up to the declaration calls goes in front of the <c>using</c>
/// statement, with the constants it may read, and the locals of the scope that it assigns are declared at the start of
/// the block. A function that nothing calls so early but that reads a variable of the scope goes into the statement,
/// wherever the source declares it.
/// </para>
/// <para>
/// [WHY] On the state machine a declaration of several variables stays as it is when a later initializer holds a split
/// point (<see cref="WaitsInLaterInitializer"/>): the passes before this one have put the split in front of the whole
/// declaration, where a statement would not bring back the order. Such a declaration still runs out of order, and in a
/// branch or loop that is flattened nothing disposes its variables (#3372). In a <c>checked</c> block, and after a
/// split point in a nested block, the split is reported instead (<see cref="UnkeptSplits"/>).
/// </para>
/// </remarks>
/// <param name="semanticModel">The semantic model of the tree of the method, or none for a body built by a
/// test.</param>
/// <param name="movesFunctions">
/// Whether the local functions go in front of the statement: for the state machine only. The stack form moves the ones
/// it needs to itself (<see cref="StackBodyLocals"/>) and refuses the others.
/// </param>
/// <param name="names">The names of the temporaries of the method, shared by its passes.</param>
internal sealed class UsingDeclarationScopes(SemanticModel? semanticModel, bool movesFunctions,
    LoweringTempNames names)
    : CSharpSyntaxRewriter, IBlockLoweringPass
{
    private readonly ImmutableArray<InvocationExpressionSyntax>.Builder _unkeptSplits =
        ImmutableArray.CreateBuilder<InvocationExpressionSyntax>();

    /// <summary>
    /// The split points in a later initializer of a declaration that stays as it is although its block is flattened
    /// (<see cref="LosesScope"/>), with the annotations of a lowered body: the state machine cannot run them in order.
    /// </summary>
    public ImmutableArray<InvocationExpressionSyntax> UnkeptSplits => _unkeptSplits.ToImmutable();

    /// <inheritdoc />
    public BlockSyntax Rewrite(BlockSyntax block) =>
        Visit(block) as BlockSyntax
        ?? throw new InvalidOperationException("Rewriting using declarations removed the block.");

    public override SyntaxNode VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) => node;

    public override SyntaxNode VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) => node;

    public override SyntaxNode VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node) => node;

    public override SyntaxNode VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) => node;

    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var visited = base.VisitBlock(node) as BlockSyntax ?? node;
        return Wrap(visited, isBody: node.Parent is null);
    }

    // { a; using var x = e; b; T F() { } c; } -> { a; T F() { } using (var x = e) { b; c; } }
    private BlockSyntax Wrap(BlockSyntax block, bool isBody)
    {
        var statements = block.Statements;
        for (var i = 0; i < statements.Count; i++)
        {
            if (!UsingCpuEmitter.TryGetUsingDeclaration(statements[i], out var declaration))
            {
                continue;
            }

            if (movesFunctions && FindLaterInitializerSplit(declaration.Declaration, semanticModel) is { } split)
            {
                if (semanticModel != null && LosesScope(split, semanticModel))
                {
                    _unkeptSplits.Add(Annotate(split, semanticModel));
                }

                continue;
            }

            // using T a = e, b = F(); where F reads a -> using T a = e; using T b = F(); so that F goes between them
            if (declaration.Declaration.Variables.Count > 1 &&
                EarlierLocalFunctions.ReadAnyResource(statements, i, declaration, semanticModel))
            {
                return Wrap(block.WithStatements(SplitDeclarators(statements, i, declaration)), isBody);
            }

            var functions = movesFunctions ? EarlierLocalFunctions.FindFunctions(statements, semanticModel) : [];
            var called = EarlierLocalFunctions.FindCalled(functions, statements, i, semanticModel);
            switch (MoveSharedLocalsOut(block, i, functions, called, out var moved))
            {
                case SharedLocals.Moved:
                    return Wrap(moved, isBody);
                case SharedLocals.Unmovable:
                    return KeepDeclaration(block, isBody);
            }

            var outside = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count);
            var inside = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count);
            Distribute(statements, i, declaration, functions, called, outside, inside);
            var scope = Wrap(SyntaxFactory.Block(inside), isBody: false);
            outside.Add(ToUsingStatement(statements[i], declaration, scope));
            return block.WithStatements(SyntaxFactory.List(outside));
        }

        return block;
    }

    /// <summary>
    /// Whether the initializer of the second or a later variable of <paramref name="declaration"/> holds a call that
    /// splits the state machine in the source, where the hoisting passes have not moved it yet.
    /// </summary>
    public static bool WaitsInLaterInitializer(VariableDeclarationSyntax declaration, SemanticModel? model) =>
        FindLaterInitializerSplit(declaration, model) is not null;

    // The first call in the source of a later initializer that splits the state machine
    private static InvocationExpressionSyntax? FindLaterInitializerSplit(VariableDeclarationSyntax declaration,
        SemanticModel? model)
    {
        for (var i = 1; model != null && i < declaration.Variables.Count; i++)
        {
            var symbol = LoweringIdentity.ForDeclaration(declaration.Variables[i], model).Symbol;
            if (symbol is { DeclaringSyntaxReferences: [var reference] } &&
                reference.GetSyntax() is VariableDeclaratorSyntax { Initializer: { } initializer } &&
                FindSplit(initializer, model.Compilation.GetCachedSemanticModel(initializer.SyntaxTree)) is { } split)
            {
                return split;
            }
        }

        return null;
    }

    private static InvocationExpressionSyntax? FindSplit(SyntaxNode node, SemanticModel model)
    {
        foreach (var descendant in node.DescendantNodes())
        {
            if (descendant is InvocationExpressionSyntax call && Classify(call, model) is not null)
            {
                return call;
            }
        }

        return null;
    }

    private static SyntaxAnnotation? Classify(InvocationExpressionSyntax call, SemanticModel model) =>
        model.GetSymbol(call) is IMethodSymbol callee
            ? AstLoweringPipeline.ClassifySplitPoint(callee, model.Compilation)
            : null;

    // [WHY] BranchRewriter moves the statements of these blocks into the list around them, and the scope of a declaration
    // that is not a statement by then ends too late or never: Dispose runs late or not at all. A loop, a branch and a
    // nested block with no split point before the declaration have the same defect and no report yet (#3372)
    // checked { using T a = e, b = <split>; }, { <split>; using T a = e, b = <split>; }
    private static bool LosesScope(InvocationExpressionSyntax split, SemanticModel semanticModel)
    {
        var model = semanticModel.Compilation.GetCachedSemanticModel(split.SyntaxTree);
        StatementSyntax? declaration = null;
        for (SyntaxNode? node = split; node is not (null or MemberDeclarationSyntax); node = node.Parent)
        {
            if (node is CheckedStatementSyntax)
            {
                return true;
            }

            if (declaration is null && node is StatementSyntax { Parent: BlockSyntax block } statement)
            {
                declaration = statement;
                if (block.Parent is BlockSyntax &&
                    block.Statements
                        .AsStackEnumerable()
                        .Any((statement, model), static (other, state) =>
                            other.SpanStart < state.statement.SpanStart &&
                            FindSplit(other, state.model) is not null))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The call of the source as a lowered body holds it: what splits there, and where it was written
    private static InvocationExpressionSyntax Annotate(InvocationExpressionSyntax split, SemanticModel semanticModel)
    {
        var compilation = semanticModel.Compilation;
        var treeOrdinal = SemanticModelExtensions.GetSyntaxTreeOrdinal(compilation, split.SyntaxTree);
        var kind = Classify(split, compilation.GetCachedSemanticModel(split.SyntaxTree))
                   ?? throw new InvalidOperationException($"The call at {split.GetLocation()} does not split the state machine.");
        return split.WithAdditionalAnnotations(
            kind,
            new SyntaxAnnotation(LoweringAnnotations.OriginalSpanAnnotationKind,
                LoweringAnnotations.FormatOriginalSpanData(split, treeOrdinal)));
    }

    // One using declaration per variable, the first one under the labels of statements[index]. C# defines a declaration
    // of several resources as one using for each, nested in their order
    private static SyntaxList<StatementSyntax> SplitDeclarators(SyntaxList<StatementSyntax> statements, int index,
        LocalDeclarationStatementSyntax declaration)
    {
        var split = ImmutableArray.CreateBuilder<StatementSyntax>(declaration.Declaration.Variables.Count);
        foreach (var variable in declaration.Declaration.Variables)
        {
            var single = declaration
                .WithDeclaration(
                    declaration.Declaration.WithVariables(SyntaxFactory.SingletonSeparatedList(variable)))
                .WithOriginalSpanFrom(declaration);
            split.Add(split.Count == 0 ? statements[index].ReplaceNode(declaration, single) : single);
        }

        return statements.ReplaceRange(statements[index], split);
    }

    // What a function called before a using declaration shares with the scope of the declaration
    private enum SharedLocals
    {
        None,
        Moved,
        Unmovable
    }

    // [WHY] A statement up to the using declaration statements[index] may call a function that assigns a local of the
    // scope: C# declares both in the block around them. The function is outside the using statement, so its locals must
    // be too, and at the start of the block, in front of every call, because C# keeps the value that a call assigned:
    // F(7); using var x = e; G(out var z); void F(int v) { z = v; }
    // -> T z = default(T); F(7); void F(int v) { z = v; } using (var x = e) { G(out z); }
    private SharedLocals MoveSharedLocalsOut(BlockSyntax block, int index,
        Dictionary<DeclarationKey, LocalFunctionStatementSyntax> functions, HashSet<DeclarationKey> called,
        out BlockSyntax moved)
    {
        moved = block;
        var shared = new HashSet<DeclarationKey>();
        foreach (var function in functions)
        {
            if (called.Contains(function.Key))
            {
                shared.UnionWith(FindReferences(function.Value));
            }
        }

        if (shared.Count == 0)
        {
            return SharedLocals.None;
        }

        var anchor = block.Statements[0];
        var plan = new LocalMovePlan();
        for (var k = index; k < block.Statements.Count; k++)
        {
            foreach (var node in block.Statements[k].DescendantNodes(static n => !IsNestedFunction(n)))
            {
                if (node is not (VariableDeclaratorSyntax or SingleVariableDesignationSyntax) ||
                    IsConstant(node) ||
                    plan.ByDeclaration.ContainsKey(node) ||
                    !shared.Contains(LoweringIdentity.ForDeclaration(node, semanticModel)))
                {
                    continue;
                }

                if (IsArrayOutsideFrame(node, block))
                {
                    return SharedLocals.Unmovable;
                }

                if (IsReportedElsewhere(node))
                {
                    continue;
                }

                if (!TryAddMoves(node, anchor, plan))
                {
                    return SharedLocals.Unmovable;
                }
            }
        }

        if (plan.ByDeclaration.Count == 0)
        {
            return SharedLocals.None;
        }

        moved = LocalDeclarationMover.Rewrite(block, plan, names);
        return SharedLocals.Moved;
    }

    // [WHY] A stack array is its declaration: C++ has no assignment of a new array to a local. The frame of the state
    // machine holds a view that the assignment sets, but a block without a barrier keeps its locals. The using
    // declaration stays in such a block, and the outputs declare the array before the function
    // (JumpedOverDeclarations). C# assigns the array at its declaration, so only a call that never runs comes first
    private bool IsArrayOutsideFrame(SyntaxNode node, BlockSyntax block) =>
        node is VariableDeclaratorSyntax &&
        StackArrayLocals.IsStackArray(semanticModel?.GetSymbol(node) as ILocalSymbol, out _) &&
        !BarrierHelper.ContainsPhaseBarrier(block);

    // [WHY] A declaration that cannot move but whose kernel another diagnostic refuses stays where it is, so that the
    // user reads that report alone and not an internal error too:
    // - The resource. C# assigns it at its declaration, so only a call that never runs can come before it (CURI0003,
    //   JumpedOverDeclarations.HasUndeclarableCapture, which asks EarlierLocalFunctions as this pass does).
    // - A stack array of a block with a barrier. An earlier call that runs can share it only by assigning the variable
    //   (CURI0091). One that never runs may read it: the array is in the frame, which every function reads.
    // - A ref local or a ref struct. C# lets no local function capture one (CS8175).
    private bool IsReportedElsewhere(SyntaxNode node) =>
        node is VariableDeclaratorSyntax
        {
            Parent.Parent: LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 }
        } or VariableDeclaratorSyntax
        {
            Initializer.Value: InitializerExpressionSyntax or StackAllocArrayCreationExpressionSyntax or
                ImplicitStackAllocArrayCreationExpressionSyntax
        } ||
        semanticModel?.GetSymbol(node) is ILocalSymbol { IsRef: true } or ILocalSymbol { Type.IsRefLikeType: true };

    // Plans the move of a local in front of anchor. False for a form of declaration that is not listed: a pattern that
    // no rule writes, or a body without a semantic model
    private bool TryAddMoves(SyntaxNode node, StatementSyntax anchor, LocalMovePlan plan)
    {
        switch (node)
        {
            // out T v, and an element of (T v, var w) = e
            case SingleVariableDesignationSyntax
            {
                Parent: DeclarationExpressionSyntax { Parent: ArgumentSyntax, Type: var type }
            }:
                return TryAddMove(node, type, anchor, plan);
            // x is T v and x is not T v, the patterns with a variable that device code has (TypeTests.PlanDeclaration)
            case SingleVariableDesignationSyntax { Parent: DeclarationPatternSyntax pattern }
                when LocalDeclarationMover.OwnerOf(pattern) is not null:
                return TryAddMove(node, pattern.Type, anchor, plan);
            case SingleVariableDesignationSyntax { Parent: ParenthesizedVariableDesignationSyntax }:
                return TryAddDeconstruction(node, anchor, plan);
            case VariableDeclaratorSyntax
            {
                Parent: VariableDeclarationSyntax
                {
                    Parent: LocalDeclarationStatementSyntax
                    {
                        UsingKeyword.RawKind: 0,
                        Parent: BlockSyntax or SwitchSectionSyntax or LabeledStatementSyntax
                    }
                } declaration
            }:
                return TryAddMove(node, declaration.Type, anchor, plan);
            default:
                return false;
        }
    }

    // var (a, (b, c)) = e and (int a, var (b, c)) = e: the variables of one var move together, as the var becomes a
    // tuple of targets. No syntax names the type of one of them, so the written type takes it from the variable
    private bool TryAddDeconstruction(SyntaxNode node, StatementSyntax anchor, LocalMovePlan plan)
    {
        var declared = node;
        while (declared.Parent is ParenthesizedVariableDesignationSyntax outer)
        {
            declared = outer;
        }

        if (declared.Parent is not DeclarationExpressionSyntax
            {
                Parent: AssignmentExpressionSyntax or ArgumentSyntax
            })
        {
            return false;
        }

        foreach (var descendant in declared.DescendantNodes())
        {
            if (descendant is not SingleVariableDesignationSyntax variable)
            {
                continue;
            }

            if (semanticModel?.GetSymbol(variable) is not ILocalSymbol local)
            {
                return false;
            }

            var type = SyntaxFactory.ParseTypeName(local.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                .WithSpilledTypeSpanFrom(variable);
            if (!TryAddMove(variable, type, anchor, plan))
            {
                return false;
            }
        }

        return true;
    }

    private bool TryAddMove(SyntaxNode node, TypeSyntax type, StatementSyntax anchor, LocalMovePlan plan)
    {
        if (semanticModel?.GetSymbol(node) is not ILocalSymbol local)
        {
            return false;
        }

        plan.Add(new LocalMove(node, local, type, anchor));
        return true;
    }

    // [WHY] A using declaration that stays keeps its scope only where the state machine leaves its block as it is, or
    // in the body itself, where the scope ends with the kernel. In a branch or loop that is flattened the resource
    // would be disposed too late (#3205)
    private static BlockSyntax KeepDeclaration(BlockSyntax block, bool isBody) =>
        isBody || !BarrierHelper.ContainsPhaseBarrier(block)
            ? block
            : throw new InvalidOperationException(
                "Curius: a local function that is called before a using declaration assigns a variable declared " +
                "after it, in a form that cannot be declared first, in a block that waits for other threads. Declare " +
                "the variable before the first call of the function.");

    // Puts every statement but the using declaration statements[index] in front of the using statement (outside) or
    // into it (inside). The statements before the declaration are outside and the ones after it inside, except the
    // constants, which are outside, and the functions: one that a statement up to the declaration calls is outside
    // (MoveSharedLocalsOut has moved the variables it uses), one that reads the resource or another variable of the
    // scope, or calls such a function, is inside, and any other is outside.
    private void Distribute(
        SyntaxList<StatementSyntax> statements,
        int index,
        LocalDeclarationStatementSyntax declaration,
        Dictionary<DeclarationKey, LocalFunctionStatementSyntax> functions,
        HashSet<DeclarationKey> called,
        ImmutableArray<StatementSyntax>.Builder outside,
        ImmutableArray<StatementSyntax>.Builder inside)
    {
        var variables = new HashSet<DeclarationKey>();
        AddDeclared(declaration, variables);
        for (var k = index + 1; k < statements.Count; k++)
        {
            if (StateMachineLocalFunctions.GetMoved(statements[k]) is null &&
                !IsConstant(EarlierLocalFunctions.Unlabel(statements[k])))
            {
                AddDeclared(statements[k], variables);
            }
        }

        var scoped = FindScopedFunctions(functions, variables, called);
        for (var k = 0; k < statements.Count; k++)
        {
            if (k == index)
            {
                continue;
            }

            var statement = statements[k];
            var isBefore = k < index;
            var inPlace = isBefore ? outside : inside;
            var declared = EarlierLocalFunctions.Unlabel(statement);
            ImmutableArray<StatementSyntax>.Builder target;
            if (declared is LocalFunctionStatementSyntax function && functions.Count > 0)
            {
                target = scoped.Contains(LoweringIdentity.ForDeclaration(function, semanticModel)) ? inside : outside;
            }
            else
            {
                target = functions.Count > 0 && IsConstant(declared) ? outside : inPlace;
            }

            if (target == inPlace)
            {
                inPlace.Add(statement);
                continue;
            }

            // A label stays where the jumps to it are: L: ;
            target.Add(declared);
            if (statement is LabeledStatementSyntax labeled)
            {
                inPlace.Add(LocalDeclarationMover.WithoutLabeledStatement(labeled));
            }
        }
    }

    // The functions that read one of variables or call such a function, without those of called
    private HashSet<DeclarationKey> FindScopedFunctions(
        Dictionary<DeclarationKey, LocalFunctionStatementSyntax> functions,
        HashSet<DeclarationKey> variables,
        HashSet<DeclarationKey> called)
    {
        var scoped = new HashSet<DeclarationKey>();
        int count;
        do
        {
            count = scoped.Count;
            foreach (var function in functions)
            {
                if (called.Contains(function.Key) || scoped.Contains(function.Key))
                {
                    continue;
                }

                var references = FindReferences(function.Value);
                if (references.Overlaps(variables) || references.Overlaps(scoped))
                {
                    scoped.Add(function.Key);
                }
            }
        }
        while (scoped.Count != count);

        return scoped;
    }

    // Whether the node is the declaration of a constant or a declarator of one
    private static bool IsConstant(SyntaxNode node) =>
        node is LocalDeclarationStatementSyntax { IsConst: true } or
            VariableDeclaratorSyntax { Parent.Parent: LocalDeclarationStatementSyntax { IsConst: true } };

    private static bool IsNestedFunction(SyntaxNode node) =>
        node is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax;

    private HashSet<DeclarationKey> FindReferences(SyntaxNode node) =>
        StateMachineLocalFunctions.FindReferences(node, semanticModel);

    private void AddDeclared(StatementSyntax statement, HashSet<DeclarationKey> keys)
    {
        foreach (var node in statement.DescendantNodes())
        {
            if (node is VariableDeclaratorSyntax or SingleVariableDesignationSyntax)
            {
                keys.Add(LoweringIdentity.ForDeclaration(node, semanticModel));
            }
        }
    }

    // using (<declaration>) { <rest> }
    private static StatementSyntax ToUsingStatement(
        StatementSyntax statement,
        LocalDeclarationStatementSyntax declaration,
        BlockSyntax body) =>
        statement is LabeledStatementSyntax labeled
            ? labeled.WithStatement(ToUsingStatement(labeled.Statement, declaration, body))
            : SyntaxFactory.UsingStatement(
                    declaration.Declaration.WithoutTrivia(),
                    null,
                    body
                )
                .WithOriginalSpanFrom(declaration);
}
