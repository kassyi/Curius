using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Lowering;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel;

/// <summary>
/// Whether a pointer points into a <c>ref struct</c> that the CPU state machine declares again on every resume (a local
/// that <see cref="FrameRefStructs.CanKeep"/> refuses, or a by-value parameter), so that it is gone after a split
/// (CURI0041).
/// </summary>
/// <remarks>
/// <see cref="StackPointerProvenance"/> reports the pointers written with <c>&amp;</c> or <c>stackalloc</c>. This rule adds
/// the fixed-size buffer of such a struct (<c>r.B</c>, <c>q->B</c>), which becomes a pointer without either. The frame
/// keeps every other struct whose buffer is used this way (<see cref="AddressExposure.FindLocals"/>), so it follows the
/// order of the writes (<see cref="CrossBarrierLiveness.FindValueLiveAcrossSplit"/>): a pointer that got another
/// address before the split is not reported.
/// </remarks>
internal static class PointerOutsideFrame
{
    /// <summary>Whether the method names a fixed-size buffer at all; without one the rule adds nothing.</summary>
    public static bool HasBuffer(MethodDeclarationSyntax method, SemanticModel model) =>
        method.DescendantNodes()
            .AsStackEnumerable()
            .Any(model, static (node, model) => node is MemberAccessExpressionSyntax member && IsBuffer(member, model));

    /// <summary>
    /// Whether <paramref name="pointer"/> points into such a struct, given whether each pointer local does
    /// (<paramref name="holds"/>).
    /// </summary>
    public static bool IsSource(ExpressionSyntax pointer, SemanticModel model, Func<ISymbol, bool> holds) =>
        pointer switch
        {
            ParenthesizedExpressionSyntax parenthesized => IsSource(parenthesized.Expression, model, holds),
            CastExpressionSyntax cast => IsSource(cast.Expression, model, holds),
            AssignmentExpressionSyntax assignment => IsSource(assignment.Right, model, holds),
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression } address =>
                IsVariable(address.Operand, model, holds),
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } step =>
                IsSource(step.Operand, model, holds),
            PostfixUnaryExpressionSyntax step => IsSource(step.Operand, model, holds),
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression or (int)SyntaxKind.SubtractExpression or (int)SyntaxKind.CoalesceExpression } offset =>
                IsSource(offset.Left, model, holds) || IsSource(offset.Right, model, holds),
            ConditionalExpressionSyntax conditional =>
                IsSource(conditional.WhenTrue, model, holds) || IsSource(conditional.WhenFalse, model, holds),
            SwitchExpressionSyntax choice => choice.Arms
                .AsStackEnumerable()
                .Any((model, holds), static (arm, state) => IsSource(arm.Expression, state.model, state.holds)),
            IdentifierNameSyntax name => model.GetSymbol(name) is ILocalSymbol { Type: IPointerTypeSymbol } local && holds(local),
            MemberAccessExpressionSyntax buffer when IsBuffer(buffer, model) => IsOwner(buffer, model, holds),
            _ => false
        };

    // Whether the variable lies in such a struct: r, r.X, r.B[i], *q, q->X, q[i]
    private static bool IsVariable(ExpressionSyntax variable, SemanticModel model, Func<ISymbol, bool> holds) =>
        variable switch
        {
            ParenthesizedExpressionSyntax parenthesized => IsVariable(parenthesized.Expression, model, holds),
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } target =>
                IsSource(target.Operand, model, holds),
            // The element of a span or an array gives no pointer source, and so do its other owners
            ElementAccessExpressionSyntax element => IsSource(element.Expression, model, holds),
            MemberAccessExpressionSyntax field when AddressExposure.IsPlainField(field, model) =>
                IsOwner(field, model, holds),
            IdentifierNameSyntax name => model.GetSymbol(name) switch
            {
                ILocalSymbol { RefKind: RefKind.None, Type.IsRefLikeType: true } local =>
                    !FrameRefStructs.CanKeep(local.Type),
                IParameterSymbol { RefKind: RefKind.None, Type.IsRefLikeType: true } => true,
                _ => false
            },
            _ => false
        };

    // The struct that holds the member: r of r.B, *q of q->B
    private static bool IsOwner(MemberAccessExpressionSyntax member, SemanticModel model, Func<ISymbol, bool> holds) =>
        member.IsKind(SyntaxKind.PointerMemberAccessExpression)
            ? IsSource(member.Expression, model, holds)
            : IsVariable(member.Expression, model, holds);

    private static bool IsBuffer(MemberAccessExpressionSyntax member, SemanticModel model) =>
        model.GetSymbol(member) is IFieldSymbol { IsFixedSizeBuffer: true };
}
