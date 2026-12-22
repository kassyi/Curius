namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Whether a delegate local holds one lambda for as long as it lives, so that a call of it runs the body of that
/// lambda.
/// </summary>
/// <remarks>
/// A local that a lambda or an anonymous method initializes holds that closure as long as no code of its member writes
/// the local again: an assignment, a deconstruction (<c>(d, y) = (other, 0)</c>), <c>??=</c>, a <c>ref</c> alias
/// (<c>ref var r = ref d; r = other;</c>), a <c>ref</c> / <c>out</c> argument or its address taken
/// (<see cref="VariableWrites.IsWritten"/>). The analyses that look at the call of a delegate (effects, spills) take
/// the lambda body for such a call, and treat the call of any other delegate as able to do anything.
/// </remarks>
internal static class DelegateSingleTarget
{
    /// <summary>
    /// The lambda or anonymous method that initializes <paramref name="local"/> when nothing writes the local after
    /// its declaration; <see langword="null"/> for a local that has no such initializer
    /// (a method group, a call, another variable, a conditional, a <c>ref</c> alias) and a local that is written
    /// again.
    /// </summary>
    public static AnonymousFunctionExpressionSyntax? TryGetLambda(ILocalSymbol local, Compilation compilation)
    {
        if (!local.TryGetDeclaringSyntax<VariableDeclaratorSyntax>(out var declarator) ||
            declarator.Initializer?.Value is not AnonymousFunctionExpressionSyntax lambda)
        {
            return null;
        }

        return VariableWrites.IsWritten(local, compilation) ? null : lambda;
    }
}
