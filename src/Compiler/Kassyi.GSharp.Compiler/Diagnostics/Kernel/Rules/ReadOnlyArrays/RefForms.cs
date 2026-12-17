using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.ReadOnlyArrays;

/// <summary>
/// Which <c>ref</c> forms cannot be written through: a <c>ref readonly</c> local or return, and an argument passed to a
/// <c>ref readonly</c> or <c>in</c> parameter. The collection of what a variable is given
/// (<see cref="AliasSources"/>) and the search for writes (<see cref="ReadOnlyArrayWriteAnalysis"/>) both ask here, so
/// that they agree.
/// </summary>
internal static class RefForms
{
    /// <summary>
    /// Whether the <c>ref</c> expression only reads: it initializes or is assigned to a <c>ref readonly</c> local, or is
    /// returned from a method that returns <c>ref readonly</c>. The <c>ref</c> in a conditional branch, a pair of
    /// parentheses or another <c>ref</c> counts as the form that holds it.
    /// </summary>
    public static bool IsReadOnly(RefExpressionSyntax reference, SemanticModel model)
    {
        SyntaxNode current = reference;
        while (current.Parent is ParenthesizedExpressionSyntax or RefExpressionSyntax ||
               (current.Parent is ConditionalExpressionSyntax conditional && conditional.Condition != current))
        {
            current = current.Parent;
        }

        return current.Parent switch
        {
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } =>
                model.GetDeclaredSymbol(declarator) is ILocalSymbol { RefKind: RefKind.RefReadOnly },
            AssignmentExpressionSyntax assignment =>
                model.GetSymbol(assignment.Left) is ILocalSymbol { RefKind: RefKind.RefReadOnly },
            ReturnStatementSyntax or ArrowExpressionClauseSyntax =>
                model.GetEnclosingSymbol(reference.SpanStart) is IMethodSymbol { RefKind: RefKind.RefReadOnly },
            _ => false
        };
    }

    /// <summary>
    /// Whether <paramref name="argument"/> (<c>f(ref x)</c>) is passed to a <c>ref readonly</c> or <c>in</c> parameter,
    /// which cannot write it.
    /// </summary>
    public static bool IsReadOnlyArgument(ArgumentSyntax argument, SemanticModel model)
    {
        if (argument.Parent?.Parent is not { } call)
        {
            return false;
        }

        var arguments = model.GetOperation(call) switch
        {
            IInvocationOperation invocation => invocation.Arguments,
            IObjectCreationOperation creation => creation.Arguments,
            _ => ImmutableArray<IArgumentOperation>.Empty
        };

        return arguments
            .AsStackEnumerable()
            .Any(
                argument,
                static (candidate, syntax) => candidate.Syntax == syntax &&
                                              candidate.Parameter is { RefKind: RefKind.In or RefKind.RefReadOnlyParameter });
    }
}
