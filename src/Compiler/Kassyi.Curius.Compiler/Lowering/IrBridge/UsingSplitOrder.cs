using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Whether the CPU state machine runs the resources of a <c>using</c> with a split point in the C# order.
/// </summary>
/// <remarks>
/// <para>
/// The split pass of the IR (<see cref="IrSplitLoweringPass"/>) writes most statements in order. The syntax passes move
/// the split of the others in front of the statement, and save only some of the operands before it (#3182). Neither
/// saves a constructor or a setter that runs before the split of a later member (#3321).
/// </para>
/// <para>
/// [WHY] There are two answers. <see cref="FindUnkept"/> names the splits that the state machine never keeps: a kernel
/// that asks for it gets CURI0062. <see cref="IsProven"/> is stricter: a kernel that leaves the choice to Curius runs on
/// stacks unless its order is proven, as stacks always keep it. A kernel that asks for the state machine is not refused
/// for a missing proof. Whether the wait changes an earlier operand depends on the elements that both use, which are
/// known only at run time, so an error for the suspicion would refuse correct kernels.
/// </para>
/// </remarks>
internal static class UsingSplitOrder
{
    /// <summary>
    /// The split points that the state machine never keeps: those in a later initializer in a <c>checked</c> block, or
    /// after a split point in a nested block, those in the scope of a labeled declaration, and those of a <c>using</c>
    /// that reads a pattern variable at one (<see cref="ReadsPatternVariableAtSplit"/>). The flat list of the state
    /// machine would not end the scope of the <c>using</c> in the first ones, and the state after the split does not
    /// have the variable in the last.
    /// </summary>
    /// <param name="prepared">The body before the split pass of the IR.</param>
    /// <param name="model">The semantic model of the method.</param>
    /// <remarks>
    /// [WHY] The splits in a block or a labeled scope are refused whatever else the kernel holds, although the state
    /// machine could keep many of them. Such a kernel runs on stacks, and moving it to the state machine would hand all
    /// its other statements to the state machine too.
    /// </remarks>
    public static ImmutableArray<InvocationExpressionSyntax> FindUnkept(BlockSyntax prepared, SemanticModel model)
    {
        var found = ImmutableArray.CreateBuilder<InvocationExpressionSyntax>();
        foreach (var node in prepared.DescendantNodesAndSelf(static node => !IsFunction(node)))
        {
            if (GetResources(node) is { } resources && ReadsPatternVariableAtSplit(resources, model))
            {
                AddSplits(resources, found);
            }

            if (node is not BlockSyntax block)
            {
                continue;
            }

            var hasSplitBefore = false;
            var isInLabeledScope = false;
            foreach (var statement in block.Statements)
            {
                if (isInLabeledScope)
                {
                    AddSplits(statement, found);
                    continue;
                }

                if (UsingCpuEmitter.TryGetUsingDeclaration(statement, out var declaration))
                {
                    if ((hasSplitBefore && block.Parent is BlockSyntax) ||
                        block.FirstAncestorOrSelf<CheckedStatementSyntax>() is not null)
                    {
                        for (var i = 1; i < declaration.Declaration.Variables.Count; i++)
                        {
                            AddSplits(declaration.Declaration.Variables[i], found);
                        }
                    }

                    isInLabeledScope = statement is LabeledStatementSyntax;
                }

                hasSplitBefore = hasSplitBefore || BarrierHelper.ContainsPhaseBarrier(statement);
            }
        }

        return found.ToImmutable();
    }

    // The resources of a using, null for another node. A split in the scope of a using is reported whatever it reads
    private static SyntaxNode? GetResources(SyntaxNode node) => node switch
    {
        UsingStatementSyntax @using => (SyntaxNode?)@using.Declaration ?? @using.Expression,
        LocalDeclarationStatementSyntax declaration when UsingTranspiler.IsUsingDeclaration(declaration) => declaration,
        _ => null
    };

    /// <summary>
    /// Whether the resources of each <c>using</c> declaration of the body, and each statement in its scope that reads a
    /// pattern variable at a split, are known to run in the C# order.
    /// </summary>
    /// <param name="prepared">The body before the split pass of the IR.</param>
    /// <param name="rewritten">The output of that pass.</param>
    /// <param name="model">The semantic model of the method.</param>
    public static bool IsProven(BlockSyntax prepared, BlockSyntax rewritten, SemanticModel model)
    {
        // [WHY] Asked before the pass: what it writes no longer shows which member the split was in
        foreach (var node in prepared.DescendantNodes(static node => !IsFunction(node)))
        {
            if (GetResources(node) is { } resources && ReadsPatternVariableBeforeSplit(resources, model))
            {
                return false;
            }

            if (node is LocalDeclarationStatementSyntax declaration && UsingTranspiler.IsUsingDeclaration(declaration) &&
                RunsMemberBeforeSplit(declaration, model))
            {
                return false;
            }
        }

        return !HasUnprovenSplit(rewritten, model);
    }

    // Whether rewritten, the output of the split pass of the IR, holds a split point in the resources of a using whose
    // order is not known: in a using statement, in a later initializer of a declaration, and in a statement that
    // ReadsPatternVariableAtSplit left in the scope of a using.
    // [WHY] A single initializer of a declaration, and another statement in the scope, are lowered as without the using.
    // They are not asked here, as the syntax passes may have saved the operands
    private static bool HasUnprovenSplit(BlockSyntax rewritten, SemanticModel model)
    {
        foreach (var node in rewritten.DescendantNodes(static node => !IsFunction(node)))
        {
            if (node is InvocationExpressionSyntax split && BarrierHelper.IsPhaseBarrier(split) &&
                !IsWritten(split, out var part) && IsChecked(part, split, model) && !IsOrdered(part, split, model))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a split point of <paramref name="part"/>, an expression, a declaration or a statement, or something
    /// after it, reads a pattern variable that it declares before the split: the variable stays in the expression, and
    /// the state after the split does not have it. Of an <c>if</c>, only the condition is asked.
    /// </summary>
    public static bool ReadsPatternVariableAtSplit(SyntaxNode part, SemanticModel model)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        var lost = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in (part is IfStatementSyntax @if ? @if.Condition : part)
                 .DescendantNodesAndSelf(static node => !IsFunction(node)))
        {
            switch (node)
            {
                case SingleVariableDesignationSyntax { Parent: not DeclarationExpressionSyntax } variable:
                    declared.Add(variable.Identifier.ValueText);
                    break;
                case InvocationExpressionSyntax call when BarrierHelper.IsPhaseBarrier(call):
                    lost.UnionWith(declared);
                    break;
                case IdentifierNameSyntax name when lost.Contains(name.Identifier.ValueText) && IsVariable(name, model):
                    return true;
            }
        }

        return false;
    }

    // Whether name, spelled like a pattern variable, is one: a member in an initializer or after a dot, or the name of
    // an argument, may be spelled the same. A name without a symbol counts as the variable
    private static bool IsVariable(IdentifierNameSyntax name, SemanticModel model) =>
        model.GetSymbol(name) is null or ILocalSymbol;

    // Whether part reads a pattern variable that it declares, and splits after that. The passes may save the operand
    // that reads it in front of the statement, where the variable is not declared: x is int p ? p + <split> : 0
    private static bool ReadsPatternVariableBeforeSplit(SyntaxNode part, SemanticModel model)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        var isRead = false;
        foreach (var node in part.DescendantNodesAndSelf(static node => !IsFunction(node)))
        {
            switch (node)
            {
                case SingleVariableDesignationSyntax { Parent: not DeclarationExpressionSyntax } variable:
                    declared.Add(variable.Identifier.ValueText);
                    break;
                case IdentifierNameSyntax name:
                    isRead |= declared.Contains(name.Identifier.ValueText) && IsVariable(name, model);
                    break;
                case InvocationExpressionSyntax call when isRead && BarrierHelper.IsPhaseBarrier(call):
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a creation under <paramref name="node"/> runs a constructor, a setter or an <c>Add</c> before a split
    /// point in the value of a later member: <c>new T(x) { P = 1, V = &lt;split&gt; }</c>.
    /// </summary>
    public static bool RunsMemberBeforeSplit(SyntaxNode node, SemanticModel model)
    {
        foreach (var descendant in node.DescendantNodesAndSelf(static inner => !IsFunction(inner)))
        {
            if (descendant is InitializerExpressionSyntax initializer && RunsBeforeSplit(initializer, model))
            {
                return true;
            }
        }

        return false;
    }

    private static bool RunsBeforeSplit(InitializerExpressionSyntax initializer, SemanticModel model)
    {
        // The elements of an array are values, which the passes order like arguments
        if (initializer.IsKind(SyntaxKind.ArrayInitializerExpression))
        {
            return false;
        }

        var runsBefore = !initializer.IsKind(SyntaxKind.ObjectInitializerExpression) ||
                         initializer.Parent switch
                         {
                             BaseObjectCreationExpressionSyntax creation =>
                                 model.GetSymbol(creation) is not IMethodSymbol { IsImplicitlyDeclared: true },
                             // The IR has no node for a with expression, and In = { V = <split> } calls the getter
                             // of In
                             _ => true
                         };
        foreach (var member in initializer.Expressions)
        {
            if (runsBefore && BarrierHelper.ContainsPhaseBarrier(member))
            {
                return true;
            }

            runsBefore |= member is not AssignmentExpressionSyntax { Left: IdentifierNameSyntax name } ||
                          !IsStoredDirectly(model.GetSymbol(name));
        }

        return false;
    }

    private static bool IsStoredDirectly(ISymbol? member) =>
        member is IFieldSymbol || (member is IPropertySymbol property && StructAbiMembers.IsAutoProperty(property));

    private static void AddSplits(SyntaxNode node, ImmutableArray<InvocationExpressionSyntax>.Builder found)
    {
        foreach (var descendant in node.DescendantNodesAndSelf(static inner => !IsFunction(inner)))
        {
            if (descendant is InvocationExpressionSyntax call && BarrierHelper.IsPhaseBarrier(call))
            {
                found.Add(call);
            }
        }
    }

    private static bool IsFunction(SyntaxNode node) =>
        node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax;

    // Whether the IR wrote the statement of split; part is what the syntax passes move the split in front of otherwise:
    // the expression or the declaration of the statement
    private static bool IsWritten(InvocationExpressionSyntax split, out SyntaxNode part)
    {
        part = split;
        while (part.Parent is not (null or StatementSyntax))
        {
            part = part.Parent;
        }

        return part.Parent is StatementSyntax statement &&
               statement.HasAnnotations(LoweringAnnotations.IrLoweredAnnotationKind);
    }

    private static bool IsChecked(SyntaxNode part, InvocationExpressionSyntax split, SemanticModel model) =>
        part.Parent switch
        {
            UsingStatementSyntax => true,
            LocalDeclarationStatementSyntax declaration when UsingTranspiler.IsUsingDeclaration(declaration) =>
                !declaration.Declaration.Variables[0].Span.Contains(split.Span) ||
                ReadsPatternVariableAtSplit(declaration, model),
            StatementSyntax statement => IsInUsingScope(statement) && ReadsPatternVariableAtSplit(statement, model),
            _ => false
        };

    private static bool IsInUsingScope(StatementSyntax statement)
    {
        for (SyntaxNode node = statement; node.Parent is { } parent; node = parent)
        {
            if (parent is UsingStatementSyntax ||
                (parent is BlockSyntax block && block.Statements
                    .AsStackEnumerable()
                    .Any(node, static (other, inner) =>
                        other.SpanStart < inner.SpanStart &&
                        UsingTranspiler.IsUsingDeclaration(EarlierLocalFunctions.Unlabel(other)))))
            {
                return true;
            }
        }

        return false;
    }

    // Whether each part that C# evaluates before split either ends before it or gives the same result after it
    private static bool IsOrdered(SyntaxNode part, InvocationExpressionSyntax split, SemanticModel model)
    {
        // The header of a loop and the operand of a switch or foreach are rewritten by passes that are not asked here
        if (part.Parent is not (ExpressionStatementSyntax or LocalDeclarationStatementSyntax or ReturnStatementSyntax or
                IfStatementSyntax or UsingStatementSyntax) ||
            ReadsPatternVariableAtSplit(part, model) || RunsMemberBeforeSplit(part, model))
        {
            return false;
        }

        // [WHY] The other threads run during the wait, so it writes memory whatever its callee does
        var wait = ExpressionEffects.Of(split, model)
            .Union(new ExpressionEffects(default, new VariableSet { Memory = true }));
        var isInBranch = false;
        // [WHY] What is moved in front of the operands further out grows on the way: a tested condition and a saved left
        // operand go there with the split, so those operands must not be changed by them either
        for (SyntaxNode node = split; node != part; node = node.Parent)
        {
            switch (node.Parent)
            {
                case null:
                    return false;
                // UsingDeclaratorSplitter makes a statement of each variable
                case VariableDeclarationSyntax { Parent: UsingStatementSyntax }:
                case VariableDeclarationSyntax { Parent: LocalDeclarationStatementSyntax declaration }
                    when UsingTranspiler.IsUsingDeclaration(declaration):
                    break;
                // ConditionalEvaluationRewriter tests the condition first, in front of everything around the operator
                case ConditionalExpressionSyntax conditional when conditional.Condition != node:
                    isInBranch = true;
                    wait = wait.Union(ExpressionEffects.Of(conditional.Condition, model));
                    break;
                case BinaryExpressionSyntax binary when binary.Right == node && model.GetSymbol(binary) is not
                    IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator }:
                    if (binary.IsKind(SyntaxKind.LogicalAndExpression) || binary.IsKind(SyntaxKind.LogicalOrExpression))
                    {
                        isInBranch = true;
                    }
                    // WarpInstructionRewriter saves the left operand, but not the conversion that follows it
                    else if (binary.IsKind(SyntaxKind.CoalesceExpression) || isInBranch ||
                             model.GetSafeConversion(binary.Left).IsUserDefined)
                    {
                        if (!IsUnchanged(binary.Left, wait, model))
                        {
                            return false;
                        }
                    }

                    wait = wait.Union(ExpressionEffects.Of(binary.Left, model));
                    break;
                case var parent:
                    foreach (var child in parent.ChildNodes())
                    {
                        if (child == node)
                        {
                            break;
                        }

                        if (!IsUnchanged(child, wait, model))
                        {
                            return false;
                        }
                    }

                    break;
            }
        }

        return true;
    }

    // Whether node runs nothing, or a value that is the same after the wait. A kind that is not listed counts as
    // changed
    private static bool IsUnchanged(SyntaxNode node, in ExpressionEffects wait, SemanticModel model)
    {
        switch (node)
        {
            case NameColonSyntax or NameEqualsSyntax or PredefinedTypeSyntax:
            case SimpleNameSyntax name when model.GetSymbol(name) is IMethodSymbol or ITypeSymbol or INamespaceSymbol:
                return true;
            // C# does not read a variable that it assigns
            case IdentifierNameSyntax { Parent: AssignmentExpressionSyntax assignment } target when
                assignment.Left == target && assignment.IsKind(SyntaxKind.SimpleAssignmentExpression):
                return assignment.Parent is InitializerExpressionSyntax
                    ? IsStoredDirectly(model.GetSymbol(target))
                    : model.GetSymbol(target) is ILocalSymbol { IsRef: false } or IParameterSymbol
                    {
                        RefKind: RefKind.None
                    };
            case ArgumentSyntax argument:
                return argument.RefKindKeyword.IsKind(SyntaxKind.None) && IsUnchanged(argument.Expression, wait, model);
            // T.F(<split>); the receiver of an instance method counts as changed
            case MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } method when
                call.Expression == method:
                return model.GetSymbol(method.Expression) is ITypeSymbol or INamespaceSymbol;
            // An earlier member of an initializer; RunsMemberBeforeSplit has asked for its setter
            case AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } member:
                return IsUnchanged(member.Right, wait, model);
            case ExpressionSyntax expression:
                return HoldsPlainReads(expression, model) &&
                       !ExpressionEffects.Of(expression, model).InterferesWith(wait);
            default:
                return false;
        }
    }

    // [WHY] ExpressionEffects reads an unknown expression as its children, so the kinds are listed here
    private static bool HoldsPlainReads(ExpressionSyntax expression, SemanticModel model)
    {
        foreach (var node in expression.DescendantNodesAndSelf())
        {
            if (node is not (LiteralExpressionSyntax or IdentifierNameSyntax or PredefinedTypeSyntax or
                    MemberAccessExpressionSyntax or ParenthesizedExpressionSyntax or CastExpressionSyntax or
                    BinaryExpressionSyntax or PrefixUnaryExpressionSyntax or CheckedExpressionSyntax or
                    DefaultExpressionSyntax) ||
                (node is ExpressionSyntax inner && model.GetSafeConversion(inner).IsUserDefined))
            {
                return false;
            }
        }

        return true;
    }
}
