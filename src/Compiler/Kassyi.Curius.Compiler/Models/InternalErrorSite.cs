namespace Kassyi.Curius.Compiler.Models;

/// <summary>
/// An internal error of the transpiler (CURI0048): which kernel or function it stopped, what the exception said, and
/// where in the user's source it was at.
/// </summary>
/// <remarks>
/// Values only (the path and the spans), so a result taken from the cache never refers to an earlier compilation. The
/// place is the node that the transpiler was at when the exception left it (<see cref="FailureNode"/>), else the name of
/// the method; it is <see cref="Location.None"/> only for a method with no source location.
/// </remarks>
/// <param name="Member">The name of the kernel, function or class that failed.</param>
/// <param name="Message">The type and the message of the exception.</param>
/// <param name="Path">The file of the place, or empty when its tree has no path or it has no source location.</param>
/// <param name="TreeOrdinal">The position of its tree in the compilation; -1 when it has no source location.</param>
/// <param name="Span">The span of the place.</param>
/// <param name="LineSpan">Its lines and columns.</param>
/// <param name="IsUsingSplit">
/// Whether the error is a split point in the resources of a <c>using</c> (<see cref="UsingSplitException"/>), which is
/// reported as CURI0003: a limit of Curius, not an internal error.
/// </param>
internal readonly record struct InternalErrorSite(string Member, string Message, string Path, int TreeOrdinal,
    TextSpan Span, LinePositionSpan LineSpan, bool IsUsingSplit = false)
{
    /// <summary>
    /// The error of <paramref name="exception"/> in <paramref name="member"/>, placed at the node that
    /// <paramref name="failure"/> kept for it, or at <paramref name="fallback"/> (the name of the method) when it kept
    /// none or the node has no place in the user's source.
    /// </summary>
    public static InternalErrorSite Create(string member, Exception exception, FailureNode? failure,
        SemanticModel semanticModel, Location fallback)
    {
        var location = Location.None;
        try
        {
            if (failure?.Find(exception) is { } node)
            {
                location = semanticModel.GetReportLocation(node);
            }
        }
        catch (Exception lookup) when (lookup is not OperationCanceledException)
        {
            // [WHY] Not swallowed: this runs because the transpilation failed, so it must not fail itself; the error is
            // reported at the name of the method instead, which is a place that needs no lookup
            location = Location.None;
        }

        if (location.SourceTree is null)
        {
            location = fallback;
        }

        return Create(member, exception, location, semanticModel.Compilation);
    }

    /// <summary>The error of <paramref name="exception"/> in <paramref name="member"/> at <paramref name="location"/>.</summary>
    public static InternalErrorSite Create(string member, Exception exception, Location location,
        Compilation compilation)
    {
        var message = Describe(exception);
        var isUsingSplit = exception is UsingSplitException;
        // The split is a place in the tree that is translated, which can be an opened copy of the user's
        location = OpenedOrigins.ToUser((exception as UsingSplitException)?.FindLocation(compilation) ?? location);
        if (location.SourceTree is not { } tree)
        {
            return new InternalErrorSite(member, message, "", -1, default, default, isUsingSplit);
        }

        var lineSpan = tree.GetLineSpan(location.SourceSpan);
        return new InternalErrorSite(member, message, lineSpan.Path,
            SemanticModelExtensions.GetSyntaxTreeOrdinal(compilation, tree), location.SourceSpan, lineSpan.Span,
            isUsingSplit);
    }

    /// <summary>
    /// The text that takes the place of the output of a kernel or function that threw: the whole exception in a comment,
    /// and an <c>#error</c>, so that the build stops where the generated code would be wrong.
    /// </summary>
    public static string CreateErrorSource(Exception exception) =>
        $"/*\n{exception}\n*/\n#error \"Internal Compiler Error: Check comments for details\"\n";

    /// <summary>The type and the message of <paramref name="exception"/>, as CURI0048 states it.</summary>
    public static string Describe(Exception exception) => exception.GetType().FullName + ": " + exception.Message;

    /// <summary>
    /// CURI0048, or CURI0003 for a split point in a <c>using</c>, at this site, in the tree of
    /// <paramref name="compilation"/> that holds it.
    /// </summary>
    public Diagnostic CreateDiagnostic(Compilation compilation) => IsUsingSplit
        ? Diagnostic.Create(CuriusDiagnostics.UnsupportedSyntax,
            SourceSiteLocations.Create(compilation, Path, TreeOrdinal, Span, LineSpan),
            GpuCodeConstraints.BarrierInUsingScope)
        : Diagnostic.Create(CuriusDiagnostics.InternalCompilerError,
            SourceSiteLocations.Create(compilation, Path, TreeOrdinal, Span, LineSpan), Member, Message);
}
