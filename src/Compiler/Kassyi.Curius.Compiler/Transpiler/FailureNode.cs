namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The syntax node that a transpilation was at when an exception left it, so that the internal error (CURI0048) of the
/// exception is reported there instead of without a location.
/// </summary>
/// <remarks>
/// One instance belongs to one kernel or device function (<see cref="MethodEmissionPlan.FailureNode"/>) and is written by
/// the one thread that transpiles it, so it holds no static or thread-bound state. It keeps the exception that it saw
/// last, never a result, so a node of an exception that a handler deeper in the call stack caught is replaced by the next
/// exception.
/// </remarks>
internal sealed class FailureNode
{
    private Exception? _exception;
    private SyntaxNode? _node;

    /// <summary>
    /// Keeps <paramref name="node"/> for <paramref name="exception"/> when no node of it is kept yet: the first node to
    /// see an exception is the innermost one, which the exception filters of the visitors reach before the outer ones.
    /// Always returns <see langword="false"/>, so a filter that calls it never selects its handler and the exception is
    /// handled exactly as without the filter.
    /// </summary>
    public bool Record(SyntaxNode node, Exception exception)
    {
        if (!ReferenceEquals(_exception, exception))
        {
            _exception = exception;
            _node = node;
        }

        return false;
    }

    /// <summary>The innermost node that saw <paramref name="exception"/>, or <see langword="null"/> when none did.</summary>
    public SyntaxNode? Find(Exception exception) => ReferenceEquals(_exception, exception) ? _node : null;
}
