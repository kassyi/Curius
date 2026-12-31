namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes the declarations that a statement needs before it, which C++ cannot write inside an expression: the variables
/// of inline declaration expressions (<c>out var x</c>, <c>is T x</c>) and of deconstruction declarations
/// (<c>var (a, (b, c)) = ...</c>), the storages of the <c>stackalloc</c> and collection expressions outside a stack
/// array declaration (<see cref="StackAllocEmitter"/>), and the variables of discard <c>out</c> arguments
/// (<see cref="DiscardOutArgument"/>), the copies of a readonly receiver that a ref getter into the receiver is called
/// on (<see cref="ReceiverCopyStorage"/>), and the memory of a <c>SharedMemory&lt;T&gt;</c> created outside a local's
/// initializer (<see cref="SharedMemoryCreationLift"/>).
/// </summary>
/// <remarks>
/// The walk does not enter a block (the body of a lambda), whose statements write their own prelude; it enters an
/// expression-bodied lambda. It does not enter a call that C# removes: <see cref="EmitVariablesOfRemovedCall"/> writes
/// the variables that the call leaves. Only the declarations are written here: a storage is zeroed or filled where its
/// expression is evaluated, so that each evaluation (in a loop condition, for example) starts from a new block as in
/// C#, and so that the elements of an initializer keep their C# order among the other operands.
/// </remarks>
internal static class StatementPrelude
{
    public static void Emit(SyntaxNode node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (RemovedCalls.IsRemovedCall(node as ExpressionSyntax, model))
        {
            return;
        }

        // The walk below starts at the children, so a creation that is the node itself is declared here
        SharedMemoryCreationLift.DeclareStorage(node, ref context);
        ReceiverCopyStorage.DeclareStorage(node, ref context);
        foreach (var desc in node.DescendantNodes(n => n == node || Enters(n, model)))
        {
            if (desc is DeclarationExpressionSyntax { Designation: SingleVariableDesignationSyntax singleVar } declExpr)
            {
                // The block around the switch declares the variable that another switch section uses (#842)
                if (SwitchSectionSharedNames.IsDeclaredBeforeSwitch(singleVar, context.Query.SemanticModel) ||
                    JumpedOverDeclarations.IsDeclaredAtScopeStart(singleVar, context.Query.SemanticModel))
                {
                    continue;
                }

                // [WHY] The C++ dialect transpiles lowered syntax trees. When a lowered declaration expression (such as
                // an inlined 'out var x') loses its original-node annotation, GetTypeSymbol cannot locate the node in
                // the semantic model and returns null. Instead of silently emitting invalid C++ ("void x;" or the former
                // fallback "auto x;"), throw an internal error so the generator reports CURI0048 for the containing method.
                var typeSymbol = context.Query.SemanticModel.GetTypeSymbol(declExpr)
                    ?? throw new InvalidOperationException(
                        $"The type of declaration expression '{declExpr}' could not be resolved from the semantic model.");

                context.Emitter.Dialect.AppendType(ref context, typeSymbol);
                context.Emitter.Writer.Append(' ');
                CppNameResolver.AppendDeclaredName(singleVar, singleVar.Identifier, ref context);
                context.Emitter.Writer.AppendLine(";");
                continue;
            }

            // A variable of var (a, (b, c)) = ...: the declaration expression has the tuple type, each variable its own
            if (desc is SingleVariableDesignationSyntax { Parent: ParenthesizedVariableDesignationSyntax } variable &&
                IsDeconstructionDeclaration(variable))
            {
                if (SwitchSectionSharedNames.IsDeclaredBeforeSwitch(variable, context.Query.SemanticModel) ||
                    JumpedOverDeclarations.IsDeclaredAtScopeStart(variable, context.Query.SemanticModel))
                {
                    continue;
                }

                var local = context.Query.SemanticModel.GetDeclaredSymbol<ILocalSymbol>(variable)
                    ?? throw new InvalidOperationException(
                        $"The variable '{variable}' of a deconstruction could not be resolved from the semantic model.");

                context.Emitter.Dialect.AppendType(ref context, local.Type);
                context.Emitter.Writer.Append(' ');
                CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
                context.Emitter.Writer.AppendLine(";");
                continue;
            }

            // x is T v: the variable is declared before the statement, and the test assigns it
            if (desc is SingleVariableDesignationSyntax { Parent: DeclarationPatternSyntax pattern } patternVariable &&
                TypeTests.PlanDeclaration(pattern, context.Query.SemanticModel) is not null &&
                context.Query.SemanticModel.GetTypeSymbol(pattern.Type) is { } patternType)
            {
                if (SwitchSectionSharedNames.IsDeclaredBeforeSwitch(patternVariable, context.Query.SemanticModel) ||
                    JumpedOverDeclarations.IsDeclaredAtScopeStart(patternVariable, context.Query.SemanticModel))
                {
                    continue;
                }

                context.Emitter.Dialect.AppendType(ref context, patternType);
                context.Emitter.Writer.Append(' ');
                CppNameResolver.AppendDeclaredName(patternVariable, patternVariable.Identifier, ref context);
                context.Emitter.Writer.AppendLine(";");
                continue;
            }

            StackAllocEmitter.DeclareStorage(desc, ref context);
            DiscardOutArgument.DeclareStorage(desc, ref context);
            ReceiverCopyStorage.DeclareStorage(desc, ref context);
            SharedMemoryCreationLift.DeclareStorage(desc, ref context);
        }
    }

    /// <summary>
    /// Writes <c>&lt;type&gt; &lt;name&gt;;</c> for each variable that <paramref name="removed"/>, a call that C#
    /// removes, leaves to the statements after it (<see cref="RemovedCallVariables"/>), unless its scope declares it
    /// earlier. A variable that can be read (<see cref="RemovedCallVariables.IsReadable"/>) is set to <c>{}</c>.
    /// </summary>
    public static void EmitVariablesOfRemovedCall(ExpressionStatementSyntax removed, ref TranspileContext context) =>
        EmitVariables(RemovedCallVariables.Find(removed, context.Query.SemanticModel), ref context);

    /// <summary>
    /// Writes the variables that the removed calls in the initializers and incrementors of <paramref name="loop"/>
    /// leave, as <see cref="EmitVariablesOfRemovedCall"/> does for a statement.
    /// </summary>
    public static void EmitVariablesOfRemovedCalls(ForStatementSyntax loop, ref TranspileContext context) =>
        EmitVariables(RemovedCallVariables.FindInLoopLists(loop, context.Query.SemanticModel), ref context);

    private static void EmitVariables(ImmutableArray<SingleVariableDesignationSyntax> variables,
        ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        foreach (var variable in variables)
        {
            var isReadable = RemovedCallVariables.IsReadable(variable, model);
            if (!SwitchSectionSharedNames.IsDeclaredBeforeSwitch(variable, model) &&
                !JumpedOverDeclarations.IsDeclaredAtScopeStart(variable, model))
            {
                var type = RemovedCallVariables.GetLocal(variable, model).Type;
                StructOrdering.RegisterUsedStructIfApplicable(type, ref context);
                context.Emitter.Dialect.AppendType(ref context, type);
                context.Emitter.Writer.Append(' ');
            }
            else if (!isReadable)
            {
                continue;
            }

            CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
            context.Emitter.Writer.AppendLine(isReadable ? " = {};" : ";");
        }
    }

    // A block writes its own prelude. A removed call can only be the expression body of a lambda here
    private static bool Enters(SyntaxNode node, SemanticModel model) =>
        node is not BlockSyntax &&
        (node.Parent is not AnonymousFunctionExpressionSyntax ||
         !RemovedCalls.IsRemovedCall(node as ExpressionSyntax, model));

    /// <summary>
    /// Whether <paramref name="designation"/> is a variable of a deconstruction declaration (<c>var (a, b) = ...</c>).
    /// </summary>
    internal static bool IsDeconstructionVariable(SingleVariableDesignationSyntax designation) =>
        designation.Parent is ParenthesizedVariableDesignationSyntax && IsDeconstructionDeclaration(designation);

    // The designation belongs to the left side of a deconstruction assignment (not a foreach or a pattern)
    private static bool IsDeconstructionDeclaration(SyntaxNode designation)
    {
        var node = designation.Parent;
        while (node is ParenthesizedVariableDesignationSyntax)
        {
            node = node.Parent;
        }

        return node is DeclarationExpressionSyntax { Parent: AssignmentExpressionSyntax assignment } declaration &&
               assignment.Left == declaration;
    }
}
