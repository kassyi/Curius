using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Whether a delegate local holds one lambda for as long as it lives, so that a call of it runs the body of that
/// lambda.
/// </summary>
/// <remarks>
/// A local that a lambda or an anonymous method initializes holds that closure as long as its member only reads the
/// local: it calls it (<c>d(x)</c>, <c>d.Invoke(x)</c>), copies its value or compares it. Any other use, also one that
/// may be a read (<c>ref d</c>, an <c>in</c> argument, which a callee can turn into a writable reference), counts as a
/// write. The analyses that look at the call of a delegate (effects, spills) take the lambda body for such a call, and
/// treat the call of any other delegate as able to do anything.
/// </remarks>
internal static class DelegateSingleTarget
{
    /// <summary>
    /// The lambda or anonymous method that initializes <paramref name="local"/> when its member only reads the local;
    /// <see langword="null"/> for a local that has no such initializer (a method group, a call, another variable, a
    /// conditional, a <c>ref</c> alias) and a local that has any other use.
    /// </summary>
    public static AnonymousFunctionExpressionSyntax? TryGetLambda(ILocalSymbol local, Compilation compilation)
    {
        if (!local.TryGetDeclaringSyntax<VariableDeclaratorSyntax>(out var declarator) ||
            declarator.Initializer?.Value is not AnonymousFunctionExpressionSyntax lambda)
        {
            return null;
        }

        return IsOnlyRead(local, compilation) ? lambda : null;
    }

    private static bool IsOnlyRead(ILocalSymbol local, Compilation compilation)
    {
        // [WHY] A local of top-level statements or of an initializer has no method whose declaration holds every use
        if (local.ContainingSymbol.GetDeclaringMember() is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            return false;
        }

        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax();
            var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
            foreach (var node in declaration.DescendantNodes())
            {
                if (node is IdentifierNameSyntax identifier && identifier.Identifier.ValueText == local.Name &&
                    model.GetSymbol(identifier).IsEqualTo(local) && !IsRead(identifier, model))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // The uses that cannot write the local; every other one, also an unknown one, may
    private static bool IsRead(ExpressionSyntax use, SemanticModel model)
    {
        while (use.Parent is ParenthesizedExpressionSyntax or
               PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
        {
            use = (ExpressionSyntax)use.Parent;
        }

        return use.Parent switch
        {
            InvocationExpressionSyntax or ConditionalAccessExpressionSyntax or ReturnStatementSyntax => true,
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Invoke", Parent: InvocationExpressionSyntax } => true,
            BinaryExpressionSyntax or IsPatternExpressionSyntax => true,
            AssignmentExpressionSyntax assignment => assignment.Right == use,
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax } => true,
            ArgumentSyntax argument => model.GetOperation(argument) is IArgumentOperation { Parameter.RefKind: RefKind.None },
            _ => false
        };
    }
}
