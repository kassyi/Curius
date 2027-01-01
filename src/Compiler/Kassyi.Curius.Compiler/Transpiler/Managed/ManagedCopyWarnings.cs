namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The warnings that the user silenced where a method is declared, carried over to its copies in a generated file: the
/// state of <c>#pragma warning</c> around the method, the <c>[Obsolete]</c> and <c>[Experimental]</c> attributes of the
/// method, in whose body C# reports no use of an obsolete or experimental member, and the severity that an
/// <c>.editorconfig</c> gives such a use in the user's file. A copy reports any other warning of its body.
/// </summary>
/// <remarks>
/// [WHY] A copy without them fails the build in generated code: a use of an <c>[Experimental]</c> member is an error
/// unless it is silenced, and a use of an <c>[Obsolete(..., error: true)]</c> member is an error that no pragma
/// silences, only the attribute on the code that uses it.
/// </remarks>
internal readonly struct ManagedCopyWarnings
{
    private const string ObsoleteName = "System.ObsoleteAttribute";
    private const string ExperimentalName = "System.Diagnostics.CodeAnalysis.ExperimentalAttribute";

    private readonly bool _disablesAll;

    // The disabled codes, or the codes that stay enabled when every other one is disabled
    private readonly ImmutableArray<string> _codes;

    // The ids of the generated members of the callees that the copy names outside the user's statements, and those that
    // the configuration of the user's file silences (the generated file has another path)
    private readonly ImmutableArray<string> _ids;

    private ManagedCopyWarnings(bool disablesAll, ImmutableArray<string> codes, ImmutableArray<string> ids)
    {
        _disablesAll = disablesAll;
        _codes = codes;
        _ids = ids;
    }

    /// <summary>
    /// The state where the body of <paramref name="declaration"/> begins, for a copy that holds the frames of
    /// <paramref name="callees"/>, the device functions whose state machines it runs.
    /// </summary>
    public static ManagedCopyWarnings Create(MemberDeclarationSyntax declaration, SemanticModel semanticModel,
        ImmutableArray<IMethodSymbol> callees = default)
    {
        var ids = ImmutableArray.CreateBuilder<string>();
        if (!callees.IsDefaultOrEmpty)
        {
            foreach (var callee in callees)
            {
                AddIds(callee, ids);
            }
        }

        AddConfiguredIds(declaration, semanticModel, ids);
        var (disablesAll, codes) = GetState(declaration);
        return new ManagedCopyWarnings(disablesAll, codes, ids.ToImmutable());
    }

    // #pragma warning disable [<code>, ...]
    // #pragma warning restore <code>, ...       (the codes restored after a disable without codes)
    // #pragma warning disable <id>, ...
    /// <summary>Writes the directives that silence in the copy what the user silenced, before the copy.</summary>
    public void Open(SourceWriter writer)
    {
        if (_disablesAll)
        {
            writer.AppendLine(GeneratedWarningCodes.DisableAllDirective);
            AppendDirective(writer, "restore", _codes);
        }
        else
        {
            AppendDirective(writer, "disable", _codes);
        }

        AppendDirective(writer, "disable", _ids);
    }

    // #pragma warning restore [<code>, ...]
    // #pragma warning disable CS0162, CS0164, ...   (after a restore without codes)
    /// <summary>Writes the directives that end those of <see cref="Open"/>, after the copy.</summary>
    public void Close(SourceWriter writer)
    {
        AppendDirective(writer, "restore", _ids);
        if (_disablesAll)
        {
            writer.AppendLine("#pragma warning restore");
            writer.AppendLine(GeneratedWarningCodes.DisableDirective);
        }
        else
        {
            AppendDirective(writer, "restore", _codes);
        }
    }

    /// <summary>
    /// Writes the attributes of a generated member of the copies of <paramref name="method"/>:
    /// <see cref="ManagedStateMachineEmitter.EditorBrowsableNever"/>, and <c>[Obsolete]</c> and <c>[Experimental]</c>
    /// when the method has them, or the property of an accessor. <c>[Obsolete]</c> is never an error: a caller is
    /// obsolete code itself, or the launcher of a kernel.
    /// </summary>
    public static void AppendAttributes(SourceWriter writer, IMethodSymbol method)
    {
        writer.AppendLine(ManagedStateMachineEmitter.EditorBrowsableNever);
        if (Find(method, ObsoleteName) is { } obsolete)
        {
            // [global::System.Obsolete(<"message"|null>[, DiagnosticId = "<id>"])]
            var message = GetMessage(obsolete) is { } text ? SymbolDisplay.FormatLiteral(text, quote: true) : "null";
            writer.Append($"[global::System.Obsolete({message}");
            if (GetDiagnosticId(obsolete) is { } id)
            {
                writer.Append($", DiagnosticId = {SymbolDisplay.FormatLiteral(id, quote: true)}");
            }

            writer.AppendLine(")]");
        }

        if (Find(method, ExperimentalName) is { } experimental && GetId(experimental) is { } experimentalId)
        {
            writer.AppendLine("[global::System.Diagnostics.CodeAnalysis.Experimental(" +
                              $"{SymbolDisplay.FormatLiteral(experimentalId, quote: true)})]");
        }
    }

    /// <summary>
    /// Silences the use of the copies of the kernel <paramref name="kernel"/> for the code after them: its launcher,
    /// which is neither obsolete nor experimental.
    /// </summary>
    public static void SilenceLauncher(SourceWriter writer, IMethodSymbol kernel)
    {
        var ids = ImmutableArray.CreateBuilder<string>();
        AddIds(kernel, ids);
        AppendDirective(writer, "disable", ids.ToImmutable());
    }

    // The ids of the obsolete and experimental members that the declaration names and whose use the configuration of its
    // file does not report as an error. A section of an .editorconfig may cover that file and not the generated one
    private static void AddConfiguredIds(MemberDeclarationSyntax declaration, SemanticModel semanticModel,
        ImmutableArray<string>.Builder ids)
    {
        if (semanticModel.Compilation.Options.SyntaxTreeOptionsProvider is not { } options)
        {
            return;
        }

        var used = ImmutableArray.CreateBuilder<string>();
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var node in declaration.DescendantNodes())
        {
            if (node is not SimpleNameSyntax ||
                semanticModel.GetSymbolInfo(node).Symbol is not { } symbol ||
                symbol is ILocalSymbol or IParameterSymbol or INamespaceSymbol or ITypeParameterSymbol ||
                !seen.Add(symbol))
            {
                continue;
            }

            AddIds(symbol, used);
            if (symbol.ContainingType is { } type && seen.Add(type))
            {
                AddIds(type, used);
            }
        }

        foreach (var id in used)
        {
            if (!ids.Contains(id) &&
                options.TryGetDiagnosticValue(declaration.SyntaxTree, id, CancellationToken.None, out var severity) &&
                severity is ReportDiagnostic.Suppress or ReportDiagnostic.Hidden or ReportDiagnostic.Info
                    or ReportDiagnostic.Warn)
            {
                ids.Add(id);
            }
        }
    }

    // The ids of the diagnostics that C# reports for a use of <symbol>, and of its generated members (AppendAttributes)
    private static void AddIds(ISymbol symbol, ImmutableArray<string>.Builder ids)
    {
        if (Find(symbol, ObsoleteName) is { } obsolete)
        {
            Add(GetDiagnosticId(obsolete) ?? (GetMessage(obsolete) is null ? "CS0612" : "CS0618"));
        }

        if (Find(symbol, ExperimentalName) is { } experimental && GetId(experimental) is { } id)
        {
            Add(id);
        }

        void Add(string id)
        {
            if (!ids.Contains(id))
            {
                ids.Add(id);
            }
        }
    }

    private static AttributeData? Find(ISymbol symbol, string name) =>
        Find(symbol.GetAttributes(), name) ??
        (symbol is IMethodSymbol { AssociatedSymbol: { } property } ? Find(property.GetAttributes(), name) : null);

    private static AttributeData? Find(ImmutableArray<AttributeData> attributes, string name) =>
        attributes
            .AsStackEnumerable()
            .FirstOrDefault(name, static (attribute, name) =>
                string.Equals(attribute.AttributeClass?.ToDisplayString(), name, StringComparison.Ordinal));

    // C# reports an empty message as none (CS0612 instead of CS0618)
    private static string? GetMessage(AttributeData obsolete) =>
        GetFirstString(obsolete) is { Length: > 0 } message ? message : null;

    private static string? GetId(AttributeData experimental) => GetFirstString(experimental);

    private static string? GetFirstString(AttributeData attribute) =>
        attribute.ConstructorArguments is [{ Value: string text }, ..] ? text : null;

    private static string? GetDiagnosticId(AttributeData obsolete)
    {
        foreach (var argument in obsolete.NamedArguments)
        {
            if (argument is { Key: "DiagnosticId", Value.Value: string id })
            {
                return id;
            }
        }

        return null;
    }

    // Follows the directives of the file up to the body, in order
    private static (bool DisablesAll, ImmutableArray<string> Codes) GetState(MemberDeclarationSyntax declaration)
    {
        var end = GetBodyStart(declaration);
        var disablesAll = false;
        var codes = ImmutableArray.CreateBuilder<string>();
        for (var directive = declaration.SyntaxTree.GetRoot().GetFirstDirective();
             directive is not null && directive.SpanStart < end;
             directive = directive.GetNextDirective())
        {
            if (directive is not PragmaWarningDirectiveTriviaSyntax { IsActive: true } pragma)
            {
                continue;
            }

            var disables = pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword);
            if (pragma.ErrorCodes.Count == 0)
            {
                disablesAll = disables;
                codes.Clear();
                continue;
            }

            foreach (var code in pragma.ErrorCodes)
            {
                // The warnings of the file header are never restored (GeneratedWarningCodes)
                if (GeneratedWarningCodes.IsHeaderCode(code) || GeneratedWarningCodes.GetId(code) is not { } id)
                {
                    continue;
                }

                if (disables == disablesAll)
                {
                    codes.Remove(id);
                }
                else if (!codes.Contains(id))
                {
                    codes.Add(id);
                }
            }
        }

        return (disablesAll, codes.ToImmutable());
    }

    private static int GetBodyStart(MemberDeclarationSyntax declaration) =>
        declaration switch
        {
            MethodDeclarationSyntax method => ((SyntaxNode?)method.Body ?? method.ExpressionBody)?.SpanStart,
            PropertyDeclarationSyntax property =>
                ((SyntaxNode?)property.AccessorList ?? property.ExpressionBody)?.SpanStart,
            _ => null
        } ?? declaration.SpanStart;

    private static void AppendDirective(SourceWriter writer, string action, ImmutableArray<string> codes)
    {
        if (codes.IsDefaultOrEmpty)
        {
            return;
        }

        writer.Append($"#pragma warning {action} ");
        for (var i = 0; i < codes.Length; i++)
        {
            writer.AppendIf(i > 0, ", ");
            writer.Append(codes[i]);
        }

        writer.AppendLine();
    }
}
