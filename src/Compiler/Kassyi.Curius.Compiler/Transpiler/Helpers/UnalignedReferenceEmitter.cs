using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// A <c>ref</c>, <c>out</c> or <c>in</c> to a member at an offset the alignment of its type does not divide
/// (<see cref="UnalignedMemberPath.IsReferenceUnaligned"/>). The code behind a reference reads and writes it with the
/// alignment of the type, which is CUDA error 716 at such an address, so the reference is never made: an <c>in</c>
/// argument is passed as an aligned copy when neither the callee nor another operand of the call can tell it from the
/// member, and any other use is CURI0003.
/// </summary>
internal static class UnalignedReferenceEmitter
{
    /// <summary>
    /// Writes the address of the copy of <paramref name="location"/>, or reports CURI0003, when a reference to it would
    /// be unaligned; <see langword="false"/>, with nothing written, when it is aligned.
    /// </summary>
    /// <param name="location">The location that the reference would name.</param>
    /// <param name="parameter">The parameter that receives the reference, or <see langword="null"/>.</param>
    /// <param name="context">The transpile context.</param>
    public static bool TryAppend(ExpressionSyntax location, IParameterSymbol? parameter, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (!UnalignedMemberPath.IsReferenceUnaligned(location, model, context.Emitter.Dialect))
        {
            return false;
        }

        if (!IsReadOnlyByCallee(parameter, model) || InterferesWithAnotherOperand(location, model) ||
            model.GetTypeSymbol(location) is not { } type ||
            !UnalignedMemberPath.TryFind(location, model, context.Emitter.Dialect, out var path))
        {
            DeconstructionAssignment.Fail(location, GpuCodeConstraints.UnalignedReference, ref context);
            return true;
        }

        // The temporary lives until the end of the full expression, which the call ends within
        context.Emitter.Writer.Append(CuriusInternalNames.Prelude.TempAddress);
        using (context.Emitter.Writer.Parentheses())
        {
            UnalignedValueReadEmitter.Append(ref context, in path, type);
        }

        return true;
    }

    /// <summary>Reports CURI0003 when a reference to <paramref name="location"/> would be unaligned.</summary>
    public static void FailIfUnaligned(ExpressionSyntax location, ref TranspileContext context)
    {
        if (UnalignedMemberPath.IsReferenceUnaligned(location, context.Query.SemanticModel, context.Emitter.Dialect))
        {
            DeconstructionAssignment.Fail(location, GpuCodeConstraints.UnalignedReference, ref context);
        }
    }

    // Whether the callee can use a copy of the argument: it only reads the parameter, writes nothing that the argument
    // could be part of while it runs (its own out and ref arguments included), and returns nothing that refers to it.
    // A constructor or instance member of a ref struct may store the reference in it, another ref struct may hold a
    // reference to the member that the callee writes through, and a volatile field is read for the writes of others
    private static bool IsReadOnlyByCallee(IParameterSymbol? parameter, SemanticModel model) =>
        parameter is
        {
            RefKind: RefKind.In or RefKind.RefReadOnlyParameter,
            ContainingSymbol: IMethodSymbol { RefKind: RefKind.None } callee
        } &&
        (callee.IsStatic || !callee.ContainingType.IsRefLikeType) &&
        !callee.Parameters
            .AsStackEnumerable()
            .Any(static other => other.Type.IsRefLikeType && !other.Type.IsArrayLikeType()) &&
        !UnalignedReceiver.HasVolatileField(parameter.Type) &&
        !UnalignedReceiver.EscapesTheCopy(callee.ReturnType) &&
        DeviceFunctionEffects.Classify(callee, model.Compilation) == DeviceFunctionEffect.None &&
        !SuspensionAnalysis.ReachesAddressTaking(callee, model.Compilation);

    // Whether another operand of the call that takes the location writes it, before or after it in the written order:
    // C# reads the location in the callee, after every operand, while the copy reads it where the operand is evaluated,
    // and the call is not sequenced for that read (EvaluationOrder only counts the reads that name the location)
    private static bool InterferesWithAnotherOperand(ExpressionSyntax location, SemanticModel model)
    {
        SyntaxNode operand = location;
        while (operand.Parent is ParenthesizedExpressionSyntax ||
               operand.Parent.IsKind(SyntaxKind.SuppressNullableWarningExpression))
        {
            operand = operand.Parent;
        }

        var read = ExpressionEffects.Of(location, model);
        switch (operand.Parent)
        {
            case ArgumentSyntax { Parent: BaseArgumentListSyntax list } argument:
                foreach (var other in list.Arguments)
                {
                    if (other != argument && Interferes(other.Expression))
                    {
                        return true;
                    }
                }

                return list.Parent switch
                {
                    InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: var receiver } }
                        => Interferes(receiver),
                    // The setter runs after the assigned value
                    ElementAccessExpressionSyntax { Expression: var receiver } element =>
                        Interferes(receiver) ||
                        (element.Parent is AssignmentExpressionSyntax assignment && assignment.Left == element &&
                         Interferes(assignment.Right)),
                    _ => false,
                };

            case BinaryExpressionSyntax binary:
                return Interferes(binary.Left == operand ? binary.Right : binary.Left);

            case AssignmentExpressionSyntax assignment:
                return Interferes(assignment.Left == operand ? assignment.Right : assignment.Left);

            default:
                // The operand of a unary operator or a conversion is the only one
                return false;
        }

        bool Interferes(ExpressionSyntax other)
        {
            var effects = ExpressionEffects.Of(other, model);
            return !effects.Writes.IsEmpty && read.InterferesWith(effects);
        }
    }
}
