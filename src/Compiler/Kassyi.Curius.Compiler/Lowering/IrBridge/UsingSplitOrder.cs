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
/// [WHY] There are two answers. <see cref="FindUnkept"/> names the splits that the state machine must not run: a kernel
/// that asks for it gets CURI0062. <see cref="IsProven"/> is stricter: a kernel that leaves the choice to Curius runs
/// on stacks unless its order is proven, as stacks always keep it. A kernel that asks for the state machine is not
/// refused for a missing proof, because its result may well be right.
/// </para>
/// </remarks>
internal static class UsingSplitOrder
{
    /// <summary>
    /// The split points that the state machine does not keep in the C# order: those for which the scope of a
    /// <c>using</c> declaration is moved into the list around it, and those in the resources of a <c>using</c> with an
    /// earlier operand whose value or effect the wait can change.
    /// </summary>
    /// <param name="prepared">The body before the split pass of the IR.</param>
    /// <param name="rewritten">The output of that pass.</param>
    /// <param name="model">The semantic model of the method.</param>
    public static ImmutableArray<InvocationExpressionSyntax> FindUnkept(BlockSyntax prepared, BlockSyntax rewritten,
        SemanticModel model)
    {
        var found = ImmutableArray.CreateBuilder<InvocationExpressionSyntax>();
        AddUnordered(rewritten, model, OrderTest.NotRefuted, found);
        AddAroundUsing(prepared, found);
        return found.ToImmutable();
    }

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
            if (node is LocalDeclarationStatementSyntax declaration && UsingTranspiler.IsUsingDeclaration(declaration) &&
                RunsMemberBeforeSplit(declaration, model))
            {
                return false;
            }
        }

        var found = ImmutableArray.CreateBuilder<InvocationExpressionSyntax>();
        AddUnordered(rewritten, model, OrderTest.Proven, found);
        return found.Count == 0;
    }

    // The splits in a later initializer in a checked block, or after a split point in a nested block, and those in the
    // scope of a labeled declaration: the flat list of the state machine would not end the scope of the using there.
    // [WHY] Refused whatever else the kernel holds, although the state machine could keep many of them. Such a kernel
    // runs on stacks, and moving it to the state machine would hand all its other statements to the state machine too
    private static void AddAroundUsing(BlockSyntax prepared,
        ImmutableArray<InvocationExpressionSyntax>.Builder found)
    {
        foreach (var node in prepared.DescendantNodesAndSelf(static node => !IsFunction(node)))
        {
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
    }

    // The split points in the resources of a using that rewritten, the output of the split pass of the IR, does not run
    // in order by test: in a using statement, in a later initializer of a declaration, and in a statement that
    // ReadsPatternVariableAtSplit left in the scope of a using.
    // [WHY] A single initializer of a declaration, and another statement in the scope, are lowered as without the using.
    // They are not asked here, as the syntax passes may have saved the operands
    private static void AddUnordered(BlockSyntax rewritten, SemanticModel model, OrderTest test,
        ImmutableArray<InvocationExpressionSyntax>.Builder found)
    {
        foreach (var node in rewritten.DescendantNodes(static node => !IsFunction(node)))
        {
            if (node is InvocationExpressionSyntax split && BarrierHelper.IsPhaseBarrier(split) &&
                !IsWritten(split, out var part) && IsChecked(part, split) && !IsOrdered(part, split, model, test))
            {
                found.Add(split);
            }
        }
    }

    /// <summary>
    /// Whether a split point of <paramref name="part"/>, an expression, a declaration or a statement, or something
    /// after it, reads a pattern variable that it declares before the split: the variable stays in the expression, and
    /// the state after the split does not have it. Of an <c>if</c>, only the condition is asked.
    /// </summary>
    public static bool ReadsPatternVariableAtSplit(SyntaxNode part)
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
                case IdentifierNameSyntax name when lost.Contains(name.Identifier.ValueText):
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

    // Whether a constructor or a setter that runs before split, in the value of a later member, writes memory, or is
    // given what the split can write. One that only fills the new value gives the same result after the wait
    private static bool IsMemberBeforeSplitRefuted(SyntaxNode part, InvocationExpressionSyntax split,
        SemanticModel model)
    {
        for (SyntaxNode node = split; node != part && node.Parent is { } parent; node = parent)
        {
            if (parent is not InitializerExpressionSyntax initializer ||
                initializer.IsKind(SyntaxKind.ArrayInitializerExpression))
            {
                continue;
            }

            if (!initializer.IsKind(SyntaxKind.ObjectInitializerExpression) ||
                initializer.Parent is not BaseObjectCreationExpressionSyntax creation ||
                model.GetSymbol(creation) is not IMethodSymbol constructor ||
                (!constructor.IsImplicitlyDeclared &&
                 IsBodyRefuted(constructor, creation.ArgumentList, split, model)))
            {
                return true;
            }

            foreach (var member in initializer.Expressions)
            {
                if (member == node)
                {
                    break;
                }

                if (member is not AssignmentExpressionSyntax { Left: IdentifierNameSyntax name } assignment)
                {
                    return true;
                }

                var symbol = model.GetSymbol(name);
                if (!IsStoredDirectly(symbol) &&
                    (symbol is not IPropertySymbol { SetMethod: { } setter } ||
                     IsBodyRefuted(setter, arguments: null, split, model)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether method writes memory, or can read memory that it and split are both given. Without arguments, the memory
    // is not known: a setter also reads through what the members before it stored
    private static bool IsBodyRefuted(IMethodSymbol method, SyntaxNode? arguments, InvocationExpressionSyntax split,
        SemanticModel model) =>
        DeviceFunctionEffects.WritesMemory(method, model.Compilation) ||
        ((arguments is null || IsReferenceGivenTo(split, arguments, model)) && ReadsElement(method, model));

    // Whether the body of method holds an element access, a dereference or a call. Storing a reference reads nothing
    private static bool ReadsElement(IMethodSymbol method, SemanticModel model)
    {
        if (!DeviceFunctionBodies.TryGet(DeviceFunctionEffects.GetDefinition(method), model.Compilation,
                out var bodies))
        {
            return true;
        }

        foreach (var body in bodies)
        {
            foreach (var node in body.DescendantNodesAndSelf())
            {
                if (node is ElementAccessExpressionSyntax or InvocationExpressionSyntax or
                        BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax ||
                    node.IsKind(SyntaxKind.PointerIndirectionExpression) ||
                    node.IsKind(SyntaxKind.PointerMemberAccessExpression))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether an array, a pointer or a value with references in node is also given to split
    private static bool IsReferenceGivenTo(InvocationExpressionSyntax split, SyntaxNode node, SemanticModel model)
    {
        foreach (var descendant in node.DescendantNodesAndSelf())
        {
            if (descendant is IdentifierNameSyntax name && model.GetTypeSymbol(name) is { } type &&
                model.GetSymbol(name) is { } symbol && (type is IPointerTypeSymbol || !type.IsUnmanagedType) &&
                IsGivenTo(split, symbol, isReference: true, model))
            {
                return true;
            }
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

    private static bool IsChecked(SyntaxNode part, InvocationExpressionSyntax split) => part.Parent switch
    {
        UsingStatementSyntax => true,
        LocalDeclarationStatementSyntax declaration when UsingTranspiler.IsUsingDeclaration(declaration) =>
            !declaration.Declaration.Variables[0].Span.Contains(split.Span) ||
            ReadsPatternVariableAtSplit(declaration),
        StatementSyntax statement => IsInUsingScope(statement) && ReadsPatternVariableAtSplit(statement),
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
    private static bool IsOrdered(SyntaxNode part, InvocationExpressionSyntax split, SemanticModel model,
        OrderTest test)
    {
        // The header of a loop and the operand of a switch or foreach are rewritten by passes that are not asked here
        if (part.Parent is not (ExpressionStatementSyntax or LocalDeclarationStatementSyntax or ReturnStatementSyntax or
                IfStatementSyntax or UsingStatementSyntax) ||
            ReadsPatternVariableAtSplit(part) ||
            (test == OrderTest.Proven
                ? RunsMemberBeforeSplit(part, model)
                : IsMemberBeforeSplitRefuted(part, split, model)))
        {
            return false;
        }

        // [WHY] The other threads run during the wait, so it writes memory whatever its callee does
        var wait = ExpressionEffects.Of(split, model)
            .Union(new ExpressionEffects(default, new VariableSet { Memory = true }));
        var isInBranch = false;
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
                        if (!Passes(binary.Left, split, wait, model, test))
                        {
                            return false;
                        }
                    }

                    break;
                case var parent:
                    foreach (var child in parent.ChildNodes())
                    {
                        if (child == node)
                        {
                            break;
                        }

                        if (!Passes(child, split, wait, model, test))
                        {
                            return false;
                        }
                    }

                    break;
            }
        }

        return true;
    }

    private static bool Passes(SyntaxNode node, InvocationExpressionSyntax split, in ExpressionEffects wait,
        SemanticModel model, OrderTest test) =>
        IsUnchanged(node, wait, model) || (test == OrderTest.NotRefuted && !IsRefuted(node, split, model));

    // Whether node writes what the split uses, or reads what the split can write: a variable that it takes by
    // reference, or memory behind an array that it is given. An exception does not count, and neither does the memory
    // of another array: such an operand gives the same value unless it throws or another thread writes there.
    // A node that is no plain operand counts as refuted
    private static bool IsRefuted(SyntaxNode node, InvocationExpressionSyntax split, SemanticModel model)
    {
        // The arguments of a constructor; IsMemberBeforeSplitRefuted has asked for its body
        if (node is ArgumentListSyntax { Parent: BaseObjectCreationExpressionSyntax } list)
        {
            foreach (var argument in list.Arguments)
            {
                if (IsRefuted(argument, split, model))
                {
                    return true;
                }
            }

            return false;
        }

        var operand = node switch
        {
            ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.None) => argument.Expression,
            AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } member => member.Right,
            // The name of a method, and the target of an assignment
            MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } method when
                call.Expression == method => null,
            ExpressionSyntax { Parent: AssignmentExpressionSyntax assignment } target when
                assignment.Left == target => null,
            ExpressionSyntax expression => expression,
            _ => null
        };
        if (operand is null)
        {
            return true;
        }

        var before = ExpressionEffects.Of(operand, model);
        var wait = ExpressionEffects.Of(split, model);
        var written = wait.Writes;
        written.Memory = false;
        return before.Writes.Overlaps(wait.Reads) || before.Writes.Overlaps(wait.Writes) || before.Writes.Memory ||
               before.Reads.Overlaps(written) || (before.Reads.Memory && ReadsMemoryOf(operand, split, model));
    }

    // Whether operand reads through a variable that split is given by reference or as an array or a pointer, or runs a
    // member of a value that holds such a reference, whose target is not known
    private static bool ReadsMemoryOf(ExpressionSyntax operand, InvocationExpressionSyntax split, SemanticModel model)
    {
        foreach (var node in operand.DescendantNodesAndSelf())
        {
            if (node is not ExpressionSyntax expression ||
                model.GetTypeSymbol(expression) is not { } type || model.GetSymbol(expression) is not { } symbol)
            {
                continue;
            }

            var isReference = type is IArrayTypeSymbol or IPointerTypeSymbol;
            if ((!isReference && !type.IsUnmanagedType && symbol is ILocalSymbol or IParameterSymbol) ||
                IsGivenTo(split, symbol, isReference, model))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsGivenTo(InvocationExpressionSyntax split, ISymbol symbol, bool isReference,
        SemanticModel model)
    {
        foreach (var argument in split.ArgumentList.Arguments)
        {
            if (!isReference && argument.RefKindKeyword.IsKind(SyntaxKind.None))
            {
                continue;
            }

            foreach (var name in argument.DescendantNodes())
            {
                if (name is IdentifierNameSyntax && model.GetSymbol(name) is { } given && given.IsEqualTo(symbol))
                {
                    return true;
                }
            }
        }

        return false;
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

    // What counts as in order: only what is known to be, or all that is not known to be out of order
    private enum OrderTest
    {
        Proven,
        NotRefuted
    }
}
