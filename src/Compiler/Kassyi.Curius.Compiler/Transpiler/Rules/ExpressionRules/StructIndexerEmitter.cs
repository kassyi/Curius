using System.Buffers;
using Kassyi.Curius.Compiler.Transpiler.Helpers.Calls;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Writes the use of an indexer of a struct that Curius emits as a call of its accessor member function
/// (<see cref="IndexerAccessorCall"/>): a read as <c>s.get_Item(i)</c>, a simple assignment statement as
/// <c>s.set_Item(i, v)</c>. Any other write, and an indexer that Curius does not write, is CURI0003 at the use.
/// </summary>
internal static class StructIndexerEmitter
{
    /// <summary>
    /// Writes <paramref name="node"/> when it reads or writes an indexer of a struct; <see langword="false"/> for any
    /// other element access.
    /// </summary>
    public static bool TryTranspileAccess(ElementAccessExpressionSyntax node, ref TranspileContext context)
    {
        if (!TryGetIndexer(node, ref context, out var indexer))
        {
            return false;
        }

        // The write of a compound assignment or a step reaches the access as its operand
        if (!TryCheckUsable(indexer, node, ref context))
        {
            return true;
        }

        if (PropertyAccessorCall.IsAssignmentTarget(node) || indexer.GetMethod is not { } getter)
        {
            DeconstructionAssignment.Fail(node, GpuCodeConstraints.StructIndexerWrite, ref context);
            return true;
        }

        // [WHY] The arguments would be evaluated into temporaries before the receiver, which C# evaluates first, so
        // BeginCall leaves them in the order C++ picks. A copy of the receiver is a temporary in front of them instead:
        // an argument may write the variable it is taken from, and nvcc takes it after the arguments
        var arguments = node.ArgumentList.Arguments;
        // A receiver that an argument binds to another variable (r[(r = ref p).X]) is found first, by its address.
        var copyType = PlanCopyType(node, indexer, ref context);
        var isRebound = copyType is null && RefBindings.IsReceiverRebound(node, context.Query.SemanticModel);
        if (copyType is null && !isRebound &&
            EvaluationOrder.LeavesArgumentsUnsequenced(node.Expression, arguments, getter, context.Query.SemanticModel))
        {
            DeconstructionAssignment.Fail(node, GpuCodeConstraints.StructIndexerReceiverInterference, ref context);
            return true;
        }

        // Two arguments that check behind a receiver that checks (w[x][100 / y, a[0]]): the receiver is found first
        var findsReceiverFirst = isRebound || (copyType is null &&
            EvaluationOrder.MustSequenceReceiverCheck(node.Expression, arguments, getter, context.Query.SemanticModel));
        var receiver = new ReceiverPlan(findsReceiverFirst ? ReceiverForm.Address : ReceiverForm.Copy, node.Expression,
            default, copyType, ReadOnlyCallee: false);
        using var sequence = copyType is null && !findsReceiverFirst
            ? EvaluationOrder.BeginCall(ref context, node, arguments, getter, node.Expression, spillAll: false)
            : EvaluationOrder.BeginReceiverCall(ref context, node, in receiver, arguments, getter);
        if (!sequence.TryAppendReceiverObject(ref context))
        {
            AppendReceiver(node, copyType, ref context);
        }

        context.Emitter.Writer.Append('.').AppendCppName(CppName.Member(IndexerAccessorCall.GetAccessorName(getter)));
        using (context.Emitter.Writer.Parentheses())
        {
            AppendArguments(node, indexer, getter, in sequence, ref context);
        }

        return true;
    }

    /// <summary>
    /// Writes <paramref name="node"/> when its target is an indexer of a struct; <see langword="false"/> for any other
    /// assignment.
    /// </summary>
    public static bool TryTranspileAssignment(AssignmentExpressionSyntax node, ref TranspileContext context)
    {
        if (node.Left.UnwrapValueWrappers() is not ElementAccessExpressionSyntax access ||
            !TryGetIndexer(access, ref context, out var indexer))
        {
            return false;
        }

        if (!TryCheckUsable(indexer, access, ref context))
        {
            return true;
        }

        if (!node.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
            node.Parent is not ExpressionStatementSyntax ||
            indexer.SetMethod is not { } setter)
        {
            DeconstructionAssignment.Fail(node, GpuCodeConstraints.StructIndexerWrite, ref context);
            return true;
        }

        if (ArgumentsInterfereWithValue(access, node.Right, ref context, out var checksInOrder))
        {
            // The order that a ref assignment makes visible (r[0] = F(ref (r = ref p))) is written out
            if (RefBindings.HoldsRefAssignment(node))
            {
                AppendSequencedStore(node, access, indexer, setter, ref context);
                return true;
            }

            DeconstructionAssignment.Fail(node, GpuCodeConstraints.StructIndexerInterference, ref context);
            return true;
        }

        // The check of the first operand that fails is the exception of C# (w[a[0], 100 / y] = b[0])
        if (checksInOrder)
        {
            AppendSequencedStore(node, access, indexer, setter, ref context);
            return true;
        }

        // C++17 evaluates the receiver of the call before its arguments, and the arguments do not interfere
        AppendReceiver(access, copyType: null, ref context);
        context.Emitter.Writer.Append('.').AppendCppName(CppName.Member(IndexerAccessorCall.GetAccessorName(setter)));
        using (context.Emitter.Writer.Parentheses())
        {
            var written = default(EvaluationOrder.CallSequence);
            AppendArguments(access, indexer, setter, in written, ref context);
            context.Emitter.Writer.AppendIf(indexer.Parameters.Length > 0, ",");
            context.Visitor.Visit(node.Right);
        }

        return true;
    }

    // ([&]() { auto&& __curius_seq_0 = <receiver>; <P> __curius_seq_1 = <argument>;
    //   __curius_seq_0.set_Item(__curius_seq_1,<value>); }())
    private static void AppendSequencedStore(AssignmentExpressionSyntax node, ElementAccessExpressionSyntax access,
        IPropertySymbol indexer, IMethodSymbol setter, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using var sequence = EvaluationOrder.BeginSequence(writer);
        var receiver = EvaluationOrder.DeclareTemp(ref context, access.Expression, reference: true);
        using var arguments = EvaluationOrder.DeclareArguments(ref context, access.ArgumentList.Arguments, setter);
        EvaluationOrder.AppendTempName(writer, receiver);
        writer.Append('.').AppendCppName(CppName.Member(IndexerAccessorCall.GetAccessorName(setter)));
        using (writer.Parentheses())
        {
            AppendArguments(access, indexer, setter, in arguments, ref context);
            writer.AppendIf(indexer.Parameters.Length > 0, ",");
            context.Visitor.Visit(node.Right);
        }
    }

    private static bool TryGetIndexer(ElementAccessExpressionSyntax access, ref TranspileContext context,
        [NotNullWhen(true)] out IPropertySymbol? indexer)
    {
        indexer = context.Query.SemanticModel.GetSymbol(access) as IPropertySymbol;
        return IndexerAccessorCall.IsStructIndexer(indexer, context.Emitter.Dialect);
    }

    // The indexer that Curius writes: declared in this compilation, with parameters the accessor functions can take, on
    // a receiver that lies at an address its alignment divides
    private static bool TryCheckUsable(IPropertySymbol indexer, ElementAccessExpressionSyntax access,
        ref TranspileContext context)
    {
        var reason = IndexerAccessorCall.GetUnsupportedReason(indexer);
        if (reason == null &&
            (indexer.DeclaringSyntaxReferences.IsEmpty ||
             !context.Query.SemanticModel.Compilation.ContainsSyntaxTree(indexer.DeclaringSyntaxReferences[0].SyntaxTree)))
        {
            reason = GpuCodeConstraints.ImportedStructIndexer;
        }

        // [WHY] The accessor reads its receiver through this with the struct's own alignment (CUDA error 716 at an odd
        // offset of a packed struct). The aligned copy of UnalignedReceiver does not plan indexers: its isolation check
        // does not look at the index arguments, and the copy would be taken before they are evaluated. A field selected
        // through a pointer (p->Inner) sits at the same offset of the struct that the pointer points to
        if (reason == null &&
            UnalignedMemberPath.LiesUnaligned(access.Expression, context.Query.SemanticModel, context.Emitter.Dialect))
        {
            reason = GpuCodeConstraints.UnalignedStructIndexer;
        }

        if (reason == null)
        {
            return true;
        }

        DeconstructionAssignment.Fail(access, reason, ref context);
        return false;
    }

    private static INamedTypeSymbol? PlanCopyType(ElementAccessExpressionSyntax access, IPropertySymbol indexer,
        ref TranspileContext context) =>
        IndexerAccessorCall.PlanCopyType(access, indexer, context.Query.SemanticModel, context.Emitter.CurrentStructType);

    // <receiver>, or <struct type>(<receiver>) when C# calls the getter on a copy of a readonly receiver (#610)
    private static void AppendReceiver(ElementAccessExpressionSyntax access, INamedTypeSymbol? copyType,
        ref TranspileContext context)
    {
        if (copyType is null)
        {
            context.Visitor.Visit(access.Expression);
            return;
        }

        context.Emitter.Dialect.AppendType(ref context, copyType);
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(access.Expression);
        }
    }

    // The arguments in the order of the parameters, each the argument that C# binds to the parameter (by name or by
    // position); an optional parameter that the access omits takes its default value
    private static void AppendArguments(ElementAccessExpressionSyntax access, IPropertySymbol indexer,
        IMethodSymbol accessor, in EvaluationOrder.CallSequence sequence, ref TranspileContext context)
    {
        var arguments = access.ArgumentList.Arguments;
        var parameters = indexer.Parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            var hasArgument = false;
            for (var j = 0; j < arguments.Count && !hasArgument; j++)
            {
                if (accessor.FindParameter(arguments, j)?.Ordinal == i)
                {
                    sequence.AppendArgument(arguments[j], parameters[i], ref context);
                    hasArgument = true;
                }
            }

            if (!hasArgument)
            {
                sequence.AppendOmittedArgument(parameters[i],
                    OmittedArgument.Plan(parameters[i], access, context.Query.SemanticModel, isMethodCall: false),
                    ref context);
            }

            context.Emitter.Writer.AppendIf(i < parameters.Length - 1, ",");
        }
    }

    // Whether two of the receiver (when it has effects of its own), the arguments and the value interfere: the call
    // would evaluate them in an order C++ does not fix. The effect of finding a variable is the binding of a ref
    // variable. <checksInOrder>: they do not, but two of them each run a check, whose order decides the exception
    private static bool ArgumentsInterfereWithValue(ElementAccessExpressionSyntax access, ExpressionSyntax value,
        ref TranspileContext context, out bool checksInOrder)
    {
        var model = context.Query.SemanticModel;
        var arguments = access.ArgumentList.Arguments;
        var isVariable = access.Expression.UnwrapParentheses() is IdentifierNameSyntax;
        var hasReceiver = access.Expression.UnwrapParentheses() is not ThisExpressionSyntax;
        var count = arguments.Count + (hasReceiver ? 2 : 1);
        var effects = ArrayPool<ExpressionEffects>.Shared.Rent(count);
        try
        {
            var next = 0;
            if (hasReceiver)
            {
                effects[next++] = isVariable
                    ? ExpressionEffects.OfLocation(access.Expression, model)
                    : ExpressionEffects.Of(access.Expression, model);
            }

            foreach (var argument in arguments)
            {
                effects[next++] = ExpressionEffects.Of(argument.Expression, model);
            }

            effects[next] = ExpressionEffects.Of(value, model);
            var operands = effects.AsSpan(0, count);
            var interferes = EvaluationOrder.LastSpilledOperand(operands) >= 0;
            checksInOrder = !interferes && EvaluationOrder.LastSequencedOperand(operands) >= 0;
            return interferes;
        }
        finally
        {
            ArrayPool<ExpressionEffects>.Shared.Return(effects, clearArray: true);
        }
    }
}
