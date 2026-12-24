namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Binds a body declared in another syntax tree than the one being transpiled (a struct's constructor, property
/// accessor, operator or <c>Dispose</c>, which may live in another file): installs a <see cref="Query"/> and a
/// <see cref="Reporter"/> for the semantic model of that tree, and puts the previous ones back.
/// </summary>
/// <remarks>
/// <code>
/// var saved = SemanticModelSwitch.Enter(ref context, body);
/// try { ... } finally { saved.Restore(ref context); }
/// </code>
/// </remarks>
internal readonly struct SemanticModelSwitch
{
    private readonly Query _query;
    private readonly Reporter _reporter;
    private readonly UnalignedReferences _references;

    private SemanticModelSwitch(Query query, Reporter reporter, UnalignedReferences references, SemanticModel model)
    {
        _query = query;
        _reporter = reporter;
        _references = references;
        Model = model;
    }

    /// <summary>The semantic model of the tree that <see cref="Enter"/> switched to.</summary>
    public SemanticModel Model { get; }

    /// <summary>
    /// Switches <paramref name="context"/> to the semantic model of the tree of <paramref name="body"/>, keeping the
    /// intrinsic map and the used structs, and the failure sink of the transpilation, and to the references of the body
    /// that may be unaligned.
    /// </summary>
    /// <param name="context">The transpilation.</param>
    /// <param name="body">The body to write, or the declaration that holds it.</param>
    /// <param name="unalignedForm">The constructor or accessor whose unaligned form is written; <see langword="null"/> otherwise.</param>
    public static SemanticModelSwitch Enter(ref TranspileContext context, SyntaxNode body,
        IMethodSymbol? unalignedForm = null)
    {
        var query = context.Query;
        var reporter = context.Reporter;
        var model = query.SemanticModel.Compilation.GetSemanticModel(body.SyntaxTree);
        context.Query = new Query(model, query.BclIntrinsicMap, query.UsedStructs);
        context.Reporter = reporter.WithSemanticModel(model);
        var references = context.Emitter.UnalignedReferences;
        context.Emitter.UnalignedReferences = context.Emitter.CallsUnalignedForms
            ? UnalignedReferences.Find(unalignedForm, body, model, context.Emitter.Dialect)
            : UnalignedReferences.None;
        return new SemanticModelSwitch(query, reporter, references, model);
    }

    /// <summary>Puts back what <see cref="Enter"/> replaced.</summary>
    public void Restore(ref TranspileContext context)
    {
        context.Query = _query;
        context.Reporter = _reporter;
        context.Emitter.UnalignedReferences = _references;
    }
}
