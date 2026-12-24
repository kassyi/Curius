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
/// The scope of a declaration would grow to the end of that list, so its variable would cross the split points after the
/// branch or loop and move into the frame, where nothing disposes it (#3205). The statement keeps the scope.
/// </para>
/// <para>
/// [WHY] C# lets the statements before the declaration call a local function declared after it. Inside the <c>using</c>
/// statement those calls would not see it, so on the state machine the local functions go in front of the statement, with
/// the constants they may read and the locals of the scope that a call before the declaration assigns.
/// </para>
/// </remarks>
/// <param name="semanticModel">The semantic model of the tree of the method, or none for a body built by a test.</param>
/// <param name="movesFunctions">
/// Whether the local functions go in front of the statement: for the state machine only. The stack form moves the ones it
/// needs to itself (<see cref="StackBodyLocals"/>) and refuses the others.
/// </param>
internal sealed class UsingDeclarationScopes(SemanticModel? semanticModel, bool movesFunctions)
    : CSharpSyntaxRewriter, IBlockLoweringPass
{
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

            var functions = movesFunctions ? FindFunctionsAfter(statements, i) : [];
            var called = FindCalled(functions, statements, i);
            switch (MoveSharedLocalsOut(block, i, functions, called, out var moved))
            {
                case SharedLocals.Moved:
                    return Wrap(moved, isBody);
                case SharedLocals.Unmovable:
                    return KeepDeclaration(block, isBody);
            }

            var outside = ImmutableArray.CreateBuilder<StatementSyntax>(i + 1);
            var inside = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count - i - 1);
            for (var k = 0; k < i; k++)
            {
                outside.Add(statements[k]);
            }

            AddRest(statements, i, declaration, functions, called, outside, inside);
            var scope = Wrap(SyntaxFactory.Block(inside), isBody: false);
            outside.Add(ToUsingStatement(statements[i], declaration, scope));
            return block.WithStatements(SyntaxFactory.List(outside));
        }

        return block;
    }

    // What a function called before a using declaration shares with the scope of the declaration
    private enum SharedLocals
    {
        None,
        Moved,
        Unmovable
    }

    // [WHY] A statement up to the using declaration statements[index] may call a function declared after it that assigns
    // a local of the scope: C# declares both in the block around them. The function goes in front of the using statement,
    // so its locals must too, and in front of the first call, because C# keeps the value a call assigned:
    // F(7); using var x = e; G(out var z); void F(int v) { z = v; }
    // -> T z = default(T); F(7); void F(int v) { z = v; } using (var x = e) { G(out z); }
    private SharedLocals MoveSharedLocalsOut(BlockSyntax block, int index,
        Dictionary<string, LocalFunctionStatementSyntax> functions, HashSet<string> called, out BlockSyntax moved)
    {
        moved = block;
        var shared = new HashSet<DeclarationKey>();
        foreach (var function in functions)
        {
            if (called.Contains(function.Key))
            {
                shared.UnionWith(StateMachineLocalFunctions.FindReferences(function.Value, semanticModel));
            }
        }

        if (shared.Count == 0)
        {
            return SharedLocals.None;
        }

        var anchor = FindFirstCall(block.Statements, index, functions);
        var plan = new LocalMovePlan();
        var isReported = HoldsSplit(block.Statements, index + 1);
        for (var k = index; k < block.Statements.Count; k++)
        {
            foreach (var node in block.Statements[k].DescendantNodes(static n => !IsNestedFunction(n)))
            {
                if (node is not (VariableDeclaratorSyntax or SingleVariableDesignationSyntax) ||
                    IsConstant(node) ||
                    plan.ByDeclaration.ContainsKey(node) ||
                    (isReported && IsResource(node)) ||
                    !shared.Contains(LoweringIdentity.ForDeclaration(node, semanticModel)))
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

        moved = LocalDeclarationMover.Rewrite(block, plan);
        return SharedLocals.Moved;
    }

    // [WHY] The analyzer reports a split point in the scope of a using declaration (CURI0062, CURI0003), so nothing runs
    // that body. Its resource goes into the statement even when an earlier call shares it, so that the user reads that
    // report alone and not an internal error for the declaration that would cross the split point
    private static bool HoldsSplit(SyntaxList<StatementSyntax> statements, int start)
    {
        for (var k = start; k < statements.Count; k++)
        {
            if (BarrierHelper.ContainsPhaseBarrier(statements[k]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsResource(SyntaxNode node) =>
        node is VariableDeclaratorSyntax
        {
            Parent.Parent: LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 }
        };

    // The first statement up to statements[index] that names one of the functions
    private static StatementSyntax FindFirstCall(SyntaxList<StatementSyntax> statements, int index,
        Dictionary<string, LocalFunctionStatementSyntax> functions)
    {
        for (var k = 0; k < index; k++)
        {
            foreach (var name in FindReadNames(statements[k]))
            {
                if (functions.ContainsKey(name))
                {
                    return statements[k];
                }
            }
        }

        return statements[index];
    }

    // Plans the move of a local in front of anchor, with the other locals of its statement: they are assigned in the
    // order of the source. False for a local that cannot be declared first and assigned later: the resource, a pattern
    // variable, a ref local or ref struct, a value that only a declaration can take, a declaration behind a label
    private bool TryAddMoves(SyntaxNode node, StatementSyntax anchor, LocalMovePlan plan)
    {
        switch (node)
        {
            case SingleVariableDesignationSyntax
            {
                Parent: DeclarationExpressionSyntax { Parent: ArgumentSyntax, Type: var type }
            }:
                return TryAddMove(node, type, anchor, plan);
            case VariableDeclaratorSyntax
            {
                Parent: VariableDeclarationSyntax
                {
                    Parent: LocalDeclarationStatementSyntax
                    {
                        UsingKeyword.RawKind: 0, Parent: BlockSyntax or SwitchSectionSyntax
                    }
                } declaration
            }:
                foreach (var variable in declaration.Variables)
                {
                    if (variable.Initializer?.Value is InitializerExpressionSyntax or
                            StackAllocArrayCreationExpressionSyntax or
                            ImplicitStackAllocArrayCreationExpressionSyntax ||
                        !TryAddMove(variable, declaration.Type, anchor, plan))
                    {
                        return false;
                    }
                }

                return true;
            default:
                return false;
        }
    }

    private bool TryAddMove(SyntaxNode node, TypeSyntax type, StatementSyntax anchor, LocalMovePlan plan)
    {
        if (type is RefTypeSyntax or ScopedTypeSyntax ||
            semanticModel?.GetSymbol(node) is not ILocalSymbol { Type.IsRefLikeType: false } local)
        {
            return false;
        }

        plan.Add(new LocalMove(node, local, type, anchor));
        return true;
    }

    // [WHY] A using declaration that stays keeps its scope only where the state machine leaves its block as it is, or in
    // the body itself, where the scope ends with the kernel. In a branch or loop that is flattened the resource would be
    // disposed too late (#3205)
    private static BlockSyntax KeepDeclaration(BlockSyntax block, bool isBody) =>
        isBody || !BarrierHelper.ContainsPhaseBarrier(block)
            ? block
            : throw new InvalidOperationException(
                "Curius: a local function that is called before a using declaration captures the resource, a pattern " +
                "variable, a ref local or a ref struct declared at or after it, in a block that waits for other " +
                "threads. Declare the variable before the first call of the function.");

    // Adds the statements after the using declaration statements[index] to inside, but its local functions and constants
    // to outside. A function that reads the resource or another variable of the scope stays with it, unless a statement
    // up to the declaration calls it: MoveSharedLocalsOut has moved the variables of that one.
    private static void AddRest(
        SyntaxList<StatementSyntax> statements,
        int index,
        LocalDeclarationStatementSyntax declaration,
        Dictionary<string, LocalFunctionStatementSyntax> functions,
        HashSet<string> called,
        ImmutableArray<StatementSyntax>.Builder outside,
        ImmutableArray<StatementSyntax>.Builder inside)
    {
        var variables = new HashSet<string>(StringComparer.Ordinal);
        AddDeclaredNames(declaration, variables);
        for (var k = index + 1; k < statements.Count; k++)
        {
            if (StateMachineLocalFunctions.GetMoved(statements[k]) is null && !IsConstant(statements[k]))
            {
                AddDeclaredNames(statements[k], variables);
            }
        }

        var stays = FindFunctionsThatStay(functions, variables, called);
        for (var k = index + 1; k < statements.Count; k++)
        {
            var statement = statements[k];
            if (functions.Count > 0 && IsConstant(statement))
            {
                outside.Add(statement);
            }
            else if (StateMachineLocalFunctions.GetMoved(statement) is { } function &&
                     functions.ContainsKey(function.Identifier.ValueText) &&
                     !stays.Contains(function.Identifier.ValueText))
            {
                // A label stays where the jumps to it are: L: ;
                outside.Add(function);
                if (StateMachineLocalFunctions.WithoutFunction(statement) is { } label)
                {
                    inside.Add(label);
                }
            }
            else
            {
                inside.Add(statement);
            }
        }
    }

    private static Dictionary<string, LocalFunctionStatementSyntax> FindFunctionsAfter(
        SyntaxList<StatementSyntax> statements, int index)
    {
        var functions = new Dictionary<string, LocalFunctionStatementSyntax>(StringComparer.Ordinal);
        for (var k = index + 1; k < statements.Count; k++)
        {
            if (StateMachineLocalFunctions.GetMoved(statements[k]) is { } function)
            {
                functions[function.Identifier.ValueText] = function;
            }
        }

        return functions;
    }

    // The names that the statements up to statements[index] read, with those of the functions they call
    private static HashSet<string> FindCalled(Dictionary<string, LocalFunctionStatementSyntax> functions,
        SyntaxList<StatementSyntax> statements, int index)
    {
        var called = new HashSet<string>(StringComparer.Ordinal);
        if (functions.Count == 0)
        {
            return called;
        }

        for (var k = 0; k <= index; k++)
        {
            called.UnionWith(FindReadNames(statements[k]));
        }

        AddCallees(functions, called);
        return called;
    }

    // Adds the functions that a called function calls to called
    private static void AddCallees(Dictionary<string, LocalFunctionStatementSyntax> functions, HashSet<string> called)
    {
        int count;
        do
        {
            count = called.Count;
            foreach (var function in functions)
            {
                if (called.Contains(function.Key))
                {
                    called.UnionWith(FindReadNames(function.Value));
                }
            }
        }
        while (called.Count != count);
    }

    // The functions that read a name of variables or call a function that stays, without those of called
    private static HashSet<string> FindFunctionsThatStay(Dictionary<string, LocalFunctionStatementSyntax> functions,
        HashSet<string> variables, HashSet<string> called)
    {
        var stays = new HashSet<string>(StringComparer.Ordinal);
        int count;
        do
        {
            count = stays.Count;
            foreach (var function in functions)
            {
                if (called.Contains(function.Key) || stays.Contains(function.Key))
                {
                    continue;
                }

                var names = FindReadNames(function.Value);
                if (names.Overlaps(variables) || names.Overlaps(stays))
                {
                    stays.Add(function.Key);
                }
            }
        }
        while (stays.Count != count);

        return stays;
    }

    // Whether the node is the declaration of a constant or a declarator of one
    private static bool IsConstant(SyntaxNode node) =>
        node is LocalDeclarationStatementSyntax { IsConst: true } or
            VariableDeclaratorSyntax { Parent.Parent: LocalDeclarationStatementSyntax { IsConst: true } };

    private static bool IsNestedFunction(SyntaxNode node) =>
        node is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax;

    private static HashSet<string> FindReadNames(SyntaxNode node)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var descendant in node.DescendantNodes())
        {
            switch (descendant)
            {
                case IdentifierNameSyntax identifier
                    when !HoistedVariableAnalysis.IsNonValueIdentifierPosition(identifier):
                    names.Add(identifier.Identifier.ValueText);
                    break;
                case GenericNameSyntax generic:
                    names.Add(generic.Identifier.ValueText);
                    break;
            }
        }

        return names;
    }

    private static void AddDeclaredNames(StatementSyntax statement, HashSet<string> names)
    {
        foreach (var node in statement.DescendantNodes())
        {
            switch (node)
            {
                case VariableDeclaratorSyntax variable:
                    names.Add(variable.Identifier.ValueText);
                    break;
                case SingleVariableDesignationSyntax designation:
                    names.Add(designation.Identifier.ValueText);
                    break;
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
