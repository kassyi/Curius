using Kassyi.Curius.Compiler.Transpiler.Rules.DeclarationRules;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>Transpiles the loop statements (for, foreach, while, do-while) to CUDA C++.</summary>
internal static class LoopStatementTranspilers
{
    /// <summary>
    /// Transpiles a standard three-part for loop statement.
    /// </summary>
    public static void TranspileForStatement(ForStatementSyntax node, ref TranspileContext context)
    {
        // The declaration, the initializers, the condition and the incrementors (not the body, which has its own)
        if (node.Declaration != null)
        {
            StatementPrelude.Emit(node.Declaration, ref context);
        }

        foreach (var initializer in node.Initializers)
        {
            StatementPrelude.Emit(initializer, ref context);
        }

        if (node.Condition != null)
        {
            StatementPrelude.Emit(node.Condition, ref context);
        }

        foreach (var incrementor in node.Incrementors)
        {
            StatementPrelude.Emit(incrementor, ref context);
        }

        UnrollPragma.EmitFor(node, ref context);
        context.Emitter.Writer.Append("for");
        using (context.Emitter.Writer.Parentheses())
        {
            TranspileForInitializers(node, ref context);
            context.Emitter.Writer.Append(';');

            TranspileForCondition(node, ref context);
            context.Emitter.Writer.Append(';');

            TranspileForIncrementors(node, ref context);
        }

        context.Emitter.Writer.AppendLine();
        LoopBodyWriter.Write(node, node.Statement, ref context);
    }

    /// <summary>
    /// Transpiles a foreach statement: an iterator source is expanded inline,
    /// anything else becomes a C++ range-based for loop.
    /// </summary>
    public static void TranspileForEachStatement(ForEachStatementSyntax node, ref TranspileContext context)
    {
        if (IteratorTypeResolver.TryResolveExternalIteratorSource(
                node.Expression,
                context.Query.SemanticModel,
                out _))
        {
            context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node, IteratorInliner.IteratorWithoutBody);
            return;
        }

        if (IteratorTypeResolver.TryResolveIteratorSource(
                node.Expression,
                context.Query.SemanticModel,
                out var sourceInvocation,
                out var iteratorMethod))
        {
            TranspileIteratorForEach(node, sourceInvocation, iteratorMethod, ref context);
            return;
        }

        if (ConstantStringForEach.TryTranspile(node, ref context) ||
            DeviceStringEmitter.TryTranspileForEach(node, ref context))
        {
            return;
        }

        TranspileRangeForEach(node, ref context);
    }

    // Inlines the body of the iterator method the loop reads from, in place of the loop.
    private static void TranspileIteratorForEach(
        ForEachStatementSyntax node,
        InvocationExpressionSyntax sourceInvocation,
        IMethodSymbol iteratorMethod,
        ref TranspileContext context
    )
    {
        if (IteratorTypeResolver.IsRecursiveIterator(iteratorMethod, context.Query.SemanticModel.Compilation))
        {
            var location = iteratorMethod.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var decl)
                ? decl.Identifier.GetLocation()
                : node.GetLocation();
            context.Reporter.Fail(
                CuriusDiagnostics.IteratorShapeNotSupported,
                location,
                iteratorMethod.Name,
                "recursive iterators are not supported");
            return;
        }

        RuntimeHelpers.EnsureSufficientExecutionStack();

        if (IteratorTypeResolver.IsGenericIEnumerable(iteratorMethod.ReturnType, out var elementType))
        {
            StructOrdering.RegisterUsedStructIfApplicable(elementType, ref context);
        }

        var compilation = context.Query.SemanticModel.Compilation;
        var forEachForExpansion =
            compilation.ContainsSyntaxTree(node.SyntaxTree) && node.Parent is LabeledStatementSyntax labeledParent
                ? (ForEachStatementSyntax)LoweringAnnotations
                    .AnnotateOriginalSpans(labeledParent, compilation)
                    .Statement
                : node;

        var expandedBlock = IteratorInliner.Expand(
            forEachForExpansion,
            iteratorMethod,
            sourceInvocation,
            new IteratorExpansionContext(context.Query.SemanticModel, context.Emitter.Dialect, context.Reporter),
            ref context.Emitter.Counters.IteratorExpansion,
            ref context.Emitter.Counters.ArgumentTemp);

        context.Visitor.VisitBlock(expandedBlock);
    }

    // Writes a C++ range-based for loop over an array-like source.
    private static void TranspileRangeForEach(ForEachStatementSyntax node, ref TranspileContext context)
    {
        StatementPrelude.Emit(node.Expression, ref context);

        // A loop variable that converts each element with a .NET conversion helper (#995) takes the raw element first:
        // for (auto __curius_foreach_e_<n> : <source>) { int x = __curius_to_i32(__curius_foreach_e_<n>); <body> }
        var model = context.Query.SemanticModel;
        var sourceElementType = model.GetTypeSymbol(node.Expression).TryGetArrayLikeElementType(out var element)
            ? element
            : null;
        var targetType = ForEachElementConversion.GetTarget(node, sourceElementType, model);
        var conversionHelper = IntegerSemantics.GetConversionHelper(sourceElementType, targetType, out var needsCast);
        // In a checked context the conversion throws OverflowException for an element that does not fit (#2265)
        var isChecked = node.Type is not RefTypeSyntax && OverflowContext.IsChecked(model, node) &&
            CheckedConversionEmitter.CanThrow(sourceElementType, targetType);
        var isRefElement = node.Type is RefTypeSyntax;
        var isConverted = conversionHelper != null || isChecked;
        var rawElement = isConverted || isRefElement ? context.Emitter.ForEachElementCounter++ : -1;

        // An inline array in a field at an odd offset of a packed struct is read element by element, from its address
        if (!isRefElement && conversionHelper == null && UnalignedInlineArrayForEach.TryTranspile(node, ref context))
        {
            return;
        }

        if (isRefElement && model.GetTypeSymbol(node.Expression)?.HasAttribute(KnownAttributes.InlineArray) == true)
        {
            // The variable refers to the elements, which are as unaligned as the inline array
            UnalignedReferenceEmitter.FailIfUnaligned(node.Expression, ref context);
        }

        context.Emitter.Writer.Append("for");
        using (context.Emitter.Writer.Parentheses())
        {
            if (isRefElement)
            {
                // The variable is a pointer to the element, declared in the body (RefLocals)
                context.Emitter.Writer.Append($"auto& {CuriusInternalNames.Lowering.ForEachElementPrefix}{rawElement}");
            }
            else if (isConverted)
            {
                context.Emitter.Writer.Append($"auto {CuriusInternalNames.Lowering.ForEachElementPrefix}{rawElement}");
            }
            else
            {
                if (node.Type.IsVar)
                {
                    context.Emitter.Writer.Append("auto ");
                }
                else
                {
                    context.Emitter.Dialect.AppendType(ref context, model.GetTypeSymbol(node.Type));
                    context.Emitter.Writer.Append(' ');
                }

                CppNameResolver.AppendDeclaredName(node, node.Identifier, ref context);
            }

            context.Emitter.Writer.Append(" : ");
            // foreach over a null array throws NullReferenceException at the loop entry in C# (#706), over a default
            // ArraySegment<T> InvalidOperationException (#1828)
            SegmentCheck.AppendForEachSource(node.Expression, ref context);
        }

        context.Emitter.Writer.AppendLine();
        if (isRefElement)
        {
            RefLocals.WriteForEachElementBody(node, rawElement, ref context);
            return;
        }

        if (!isConverted)
        {
            LoopBodyWriter.Write(node, node.Statement, ref context);
            return;
        }

        TranspileConvertedElementBody(node, sourceElementType, targetType, isChecked, conversionHelper, needsCast,
            rawElement, ref context);
    }

    // { <type> x = <helper>(__curius_foreach_e_<n>); <body> }; in a checked context the element is converted by the
    // function that tests it (__curius_narrow_checked<T,V>((V)(__curius_foreach_e_<n>),<site>)), which reads the value of
    // a Nullable element and wraps the result for a Nullable variable
    private static void TranspileConvertedElementBody(ForEachStatementSyntax node, ITypeSymbol? sourceType,
        ITypeSymbol? targetType, bool isChecked, string? conversionHelper, bool needsCast, int rawElement,
        ref TranspileContext context)
    {
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Dialect.AppendType(ref context, targetType);
            context.Emitter.Writer.Append(' ');
            CppNameResolver.AppendDeclaredName(node, node.Identifier, ref context);
            context.Emitter.Writer.Append(" = ");
            if (isChecked)
            {
                UserDefinedConversionHelper.WriteOperand writeElement = (ref TranspileContext c) =>
                    c.Emitter.Writer.Append($"{CuriusInternalNames.Lowering.ForEachElementPrefix}{rawElement}");
                if (sourceType is not null && targetType is not null &&
                    CheckedConversionEmitter.ReadsNullableValue(sourceType, targetType))
                {
                    // C# throws InvalidOperationException for an element without a value, which nothing here tests
                    context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node.Type,
                        GpuCodeConstraints.CheckedNullableForEach);
                    context.Visitor.AppendUnsupportedPlaceholder(node.Type);
                }
                else if (sourceType is not null && targetType is not null &&
                    CheckedConversionEmitter.IsTuple(sourceType, targetType, out _, out _))
                {
                    TupleConversions.Append(sourceType, targetType, writeElement, ref context, node.Expression);
                }
                else
                {
                    CheckedConversionEmitter.TryAppend(sourceType, targetType, operandRange: null, node.Expression,
                        writeElement, ref context);
                }
            }
            else
            {
                if (needsCast)
                {
                    using (context.Emitter.Writer.Parentheses())
                    {
                        context.Emitter.Dialect.AppendType(ref context, targetType);
                    }
                }

                context.Emitter.Writer.Append(conversionHelper);
                using (context.Emitter.Writer.Parentheses())
                {
                    context.Emitter.Writer.Append($"{CuriusInternalNames.Lowering.ForEachElementPrefix}{rawElement}");
                }
            }

            context.Emitter.Writer.AppendLine(";");
            LoopBodyWriter.WriteInOpenScope(node, node.Statement, visitBlockDirectlyWhenUnlabeled: true, ref context);
        }
    }

    private static void TranspileForInitializers(ForStatementSyntax node, ref TranspileContext context)
    {
        if (node.Declaration != null)
        {
            if (RefLocals.TryWriteForDeclaration(node.Declaration, ref context))
            {
                return;
            }

            var typeSymbol = VariableDeclarationTranspilerRule.GetDeclaredType(node.Declaration.Type, ref context);
            var isPointer = typeSymbol?.TypeKind == TypeKind.Pointer;
            DeclarationTranspilerHelper.TranspileCombinedDeclarations(
                node.Declaration.Variables, typeSymbol, node.Declaration.Type.IsVar, isPointer, ref context);
        }
        else
        {
            TranspileCommaSeparatedExpressions(node.Initializers, ref context);
        }
    }

    private static void TranspileForCondition(ForStatementSyntax node, ref TranspileContext context)
    {
        if (node.Condition != null)
        {
            context.Visitor.Visit(node.Condition);
        }
    }

    private static void TranspileForIncrementors(ForStatementSyntax node, ref TranspileContext context) =>
        TranspileCommaSeparatedExpressions(node.Incrementors, ref context);

    private static void TranspileCommaSeparatedExpressions(SeparatedSyntaxList<ExpressionSyntax> expressions,
        ref TranspileContext context)
    {
        for (var i = 0; i < expressions.Count; i++)
        {
            context.Visitor.Visit(expressions[i]);
            if (i < expressions.Count - 1)
            {
                context.Emitter.Writer.Append(',');
            }
        }
    }

    /// <summary>
    /// Transpiles a while loop statement, hoisting inline declarations from the condition expression.
    /// </summary>
    public static void TranspileWhileStatement(WhileStatementSyntax node, ref TranspileContext context)
    {
        StatementPrelude.Emit(node.Condition, ref context);
        UnrollPragma.EmitFor(node, ref context);
        context.Emitter.Writer.Append("while");
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(node.Condition);
        }

        context.Emitter.Writer.AppendLine();
        LoopBodyWriter.Write(node, node.Statement, ref context);
    }

    /// <summary>
    /// Transpiles a do-while loop statement.
    /// </summary>
    public static void TranspileDoStatement(DoStatementSyntax node, ref TranspileContext context)
    {
        StatementPrelude.Emit(node.Condition, ref context);
        UnrollPragma.EmitFor(node, ref context);
        context.Emitter.Writer
            .Append("do")
            .AppendLine();
        LoopBodyWriter.Write(node, node.Statement, ref context);
        context.Emitter.Writer.Append("while");
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(node.Condition);
        }

        context.Emitter.Writer.AppendLine(";");
    }
}
