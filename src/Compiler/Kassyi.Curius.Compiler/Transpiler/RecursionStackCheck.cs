using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes the first statement of a function that can call itself (<see cref="RecursionCycles"/>):
/// <c>__curius_ensure_stack(&lt;site&gt;);</c>, with the bytes of <see cref="RecursionStackReserve"/> as a second
/// argument when what runs until the next check is large. The CPU preludes compare the stack pointer with the low end
/// of the stack of the GPU thread and fail with <c>InsufficientExecutionStackException</c> from the place of the
/// function, where C# fails with <c>StackOverflowException</c>; the CUDA prelude has no instruction for it.
/// </summary>
internal static class RecursionStackCheck
{
    /// <summary>The message of the failure, the one <c>CuriusErrorMapper</c> gives <c>InsufficientExecutionStack</c>.</summary>
    public const string Message = "Insufficient stack to continue executing the program.";

    /// <summary>The trap kind of the error site, apart from the other sites at the same place.</summary>
    public const string TrapKind = "StackExhausted";

    /// <summary>
    /// Writes the check at the start of <paramref name="plan"/>'s body when its method can call itself. A kernel is never
    /// called by device code and has none.
    /// </summary>
    public static void WritePrologue(in MethodEmissionPlan plan, ref TranspileContext context)
    {
        if (plan.Kind != MethodEmissionKind.Kernel && plan.Symbol is { } symbol)
        {
            WriteForMember(symbol, plan.Declaration, plan.Declaration.Identifier, ref context);
        }
    }

    /// <summary>
    /// The function whose body <see cref="TryWrite"/> may start with the check: <paramref name="Member"/> is the method
    /// that can call itself, <paramref name="Declaration"/> the declaration that places the failure, and
    /// <paramref name="Identifier"/> the token that names it.
    /// </summary>
    public readonly record struct Entry(IMethodSymbol Member, SyntaxNode Declaration, SyntaxToken Identifier);

    /// <summary>
    /// Writes the check when the function of <paramref name="entry"/> can call itself, and returns whether it did.
    /// </summary>
    public static bool TryWrite(Entry entry, ref TranspileContext context)
    {
        if (!Needs(entry, ref context))
        {
            return false;
        }

        Write(entry.Declaration, entry.Identifier, GetSourceName(entry.Member),
            RecursionCycles.GetReserve(entry.Member, context.Query.SemanticModel.Compilation), ref context);
        return true;
    }

    /// <summary>
    /// Whether the function of <paramref name="entry"/> can call itself, so that its body starts with the check.
    /// </summary>
    public static bool Needs(Entry entry, ref TranspileContext context) =>
        RecursionCycles.IsRecursive(entry.Member, context.Query.SemanticModel.Compilation);

    /// <summary>
    /// Writes the check at the start of the body of <paramref name="member"/> (a struct constructor) when it can call
    /// itself.
    /// </summary>
    public static void WriteForMember(IMethodSymbol member, SyntaxNode declaration, SyntaxToken identifier,
        ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        if (RecursionCycles.IsRecursive(member, compilation))
        {
            Write(declaration, identifier, GetSourceName(member), RecursionCycles.GetReserve(member, compilation),
                ref context);
        }
    }

    /// <summary>
    /// Writes the check at the start of the implementation of <paramref name="function"/>, a local function of a
    /// recursive group (the groups that are written as implementations are the recursive ones).
    /// </summary>
    public static void WriteForLocalFunction(LocalFunctionStatementSyntax function, ref TranspileContext context) =>
        Write(function, function.Identifier, context.Emitter.CurrentMemberName ?? "",
            GetLocalFunctionReserve(function, context.Query.SemanticModel), ref context);

    /// <summary>
    /// The reserve of the check of <paramref name="function"/>, which may be a copy that lowering wrote.
    /// </summary>
    public static RecursionStackReserve GetLocalFunctionReserve(LocalFunctionStatementSyntax function,
        SemanticModel model) =>
        SuspensionAnalysis.GetRecursiveDeclaration(function, model) is { } original &&
        model.Compilation.GetCachedSemanticModel(original.SyntaxTree).GetDeclaredSymbol<IMethodSymbol>(original) is
            { } symbol
            ? RecursionCycles.GetLocalFunctionReserve(symbol, model.Compilation)
            : default;

    /// <summary>
    /// The place of a failure of the function declared by <paramref name="declaration"/>: the identifier that names it,
    /// or, for a closed copy of a generic declaration, the place of the user's declaration that the report maps it to.
    /// </summary>
    public static Location GetPlace(SemanticModel model, SyntaxNode declaration, SyntaxToken identifier)
    {
        var location = model.GetReportLocation(declaration);
        return location.SourceTree == declaration.SyntaxTree && location.SourceSpan == declaration.Span
            ? identifier.GetLocation()
            : location;
    }

    // The name the source has for <member>: the type of a constructor, the property of an accessor
    private static string GetSourceName(IMethodSymbol member) => member.MethodKind == MethodKind.Constructor
        ? member.ContainingType.Name
        : member.AssociatedSymbol?.Name ?? member.Name;

    // __curius_ensure_stack(<site>u); or __curius_ensure_stack(<site>u, <bytes>u);
    // [WHY] The start of a property or a constructor is in no method, so the source gives no name there and the
    // caller's is used. The name of the kernel would give one site ID two entries when two kernels use the struct
    // (CURI0103)
    private static void Write(SyntaxNode declaration, SyntaxToken identifier, string memberName,
        RecursionStackReserve reserve, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var location = GetPlace(model, declaration, identifier);
        ErrorSiteArgument site;
        if ((context.Emitter.ErrorSites ?? context.Emitter.ThrowSites) is { } table)
        {
            var name = ErrorSiteTable.GetSourceMemberName(declaration, model) ?? memberName;
            site = ErrorSiteArgument.FromSiteId(table.Register(location, name, Message, TrapKind));
        }
        else
        {
            site = ErrorSiteArgument.FromMessage($"{Message} at {SourcePlace.Format(location)}");
        }

        var writer = context.Emitter.Writer;
        writer.Append($"{CuriusInternalNames.Prelude.EnsureStack}(");
        if (site.SiteId != 0u)
        {
            writer.Append($"{site.SiteId}u");
        }
        else
        {
            CppStringLiteral.Append(writer, site.Message);
        }

        writer.AppendIf(reserve.Native > 0, $", {reserve.Native}u");
        writer.AppendLine(");");
    }
}
