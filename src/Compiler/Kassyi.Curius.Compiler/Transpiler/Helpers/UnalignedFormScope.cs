namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// The writing of a definition outside a method body (a struct with its constructors, accessors and operators, a
/// <c>Dispose</c>, a comparison member) whose bodies may call unaligned forms (<see cref="UnalignedForms"/>): the text of
/// the definition also holds the forms, declared in front of it and defined after it, so a record of the definition
/// alone is complete.
/// </summary>
/// <remarks>
/// <code>
/// var scope = UnalignedFormScope.Begin(ref context);
/// try { ... scope.Complete(ref context); } finally { scope.Restore(ref context); }
/// </code>
/// </remarks>
internal readonly struct UnalignedFormScope
{
    private readonly SourceWriter? _outer;
    private readonly ImmutableArray<IMethodSymbol>.Builder? _outerForms;
    private readonly UnalignedReferences? _outerReferences;

    // Whether Begin replaced the writer: not inside a form, whose caller holds the forms that the definition calls
    private readonly bool _isRedirected;

    private UnalignedFormScope(in TranspileContext context)
    {
        _outer = context.Emitter.Writer;
        _outerForms = context.Emitter.CalledUnalignedForms;
        _outerReferences = context.Emitter.UnalignedReferences;
        _isRedirected = !context.Emitter.LeavesUnalignedFormsToCaller;
    }

    /// <summary>Redirects the writer to the text of the definition. Only the CUDA output has unaligned forms.</summary>
    public static UnalignedFormScope Begin(ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda)
        {
            return default;
        }

        var scope = new UnalignedFormScope(in context);
        context.Emitter.CallsUnalignedForms = true;
        context.Emitter.UnalignedReferences = UnalignedReferences.None;
        if (scope._isRedirected)
        {
            context.Emitter.Writer = new SourceWriter();
            context.Emitter.CalledUnalignedForms = ImmutableArray.CreateBuilder<IMethodSymbol>();
        }

        return scope;
    }

    /// <summary>Writes the definition, with the forms that it calls, to the writer that <see cref="Begin"/> replaced.</summary>
    public void Complete(ref TranspileContext context)
    {
        if (_isRedirected && _outer is { } outer)
        {
            UnalignedForms.WriteDefinitions(outer, context.Emitter.Writer.ToString(), ref context);
        }
    }

    /// <summary>Puts back what <see cref="Begin"/> replaced.</summary>
    public void Restore(ref TranspileContext context)
    {
        if (_outer is not { } outer || _outerForms is not { } outerForms || _outerReferences is not { } outerReferences)
        {
            return;
        }

        context.Emitter.CallsUnalignedForms = false;
        context.Emitter.UnalignedReferences = outerReferences;
        if (_isRedirected)
        {
            context.Emitter.Writer.Dispose();
            context.Emitter.Writer = outer;
            context.Emitter.CalledUnalignedForms = outerForms;
        }
    }
}
