using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>
/// Walks a state of the lowered state machine and tells whether an <c>out</c> argument has its value when the state goes
/// on (<see cref="SpanAcrossStates"/>, <see cref="ParameterAcrossStates"/>).
/// </summary>
/// <param name="semanticModel">The semantic model of the tree that declares the kernel or device function.</param>
internal abstract class LoweredStateWalker(SemanticModel semanticModel) : CSharpSyntaxWalker
{
    private int _suspendingCallDepth;

    /// <summary>The semantic model of the tree that declares the kernel or device function.</summary>
    protected SemanticModel SemanticModel { get; } = semanticModel;

    public override void VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        var suspends = node.Expression is IdentifierNameSyntax
        {
            Identifier.ValueText: CuriusInternalNames.SuspendingCall.ResumeCall
        };
        _suspendingCallDepth += suspends ? 1 : 0;
        base.VisitInvocationExpression(node);
        _suspendingCallDepth -= suspends ? 1 : 0;
    }

    // Whether node is an argument of the call itself: __curius_resume(<callee>(<node>, ...), <frame index>)
    protected static bool IsArgumentOfSuspendingCall(ArgumentSyntax node) =>
        node.Parent?.Parent is InvocationExpressionSyntax
        {
            Parent: ArgumentSyntax
            {
                Parent.Parent: InvocationExpressionSyntax
                {
                    Expression: IdentifierNameSyntax
                    {
                        Identifier.ValueText: CuriusInternalNames.SuspendingCall.ResumeCall
                    }
                }
            }
        };

    /// <summary>
    /// Whether the call around the visited <c>out</c> argument <paramref name="node"/> leaves the value it wrote there. The
    /// callee of a suspending call may write it and then split (<see cref="OutParameterSplit"/>), which loses the value.
    /// </summary>
    protected bool KeepsOutValue(ArgumentSyntax node) =>
        _suspendingCallDepth == 0 || !OutParameterSplit.IsWrittenBeforeASplit(node, SemanticModel);
}
