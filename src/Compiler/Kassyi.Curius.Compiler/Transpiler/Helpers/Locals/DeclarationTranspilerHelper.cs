namespace Kassyi.Curius.Compiler.Transpiler.Helpers.Locals;

internal static class DeclarationTranspilerHelper
{
    public static void TranspileCombinedDeclarations(
        SeparatedSyntaxList<VariableDeclaratorSyntax> variables,
        ITypeSymbol? typeSymbol,
        bool isVar,
        bool isPointer,
        ref TranspileContext context)
    {
        if (isVar)
        {
            context.Emitter.Writer.Append("auto");
        }
        else
        {
            if (isPointer && typeSymbol is IPointerTypeSymbol pointerType)
            {
                context.Emitter.Dialect.AppendType(ref context, pointerType.PointedAtType);
            }
            else
            {
                context.Emitter.Dialect.AppendType(ref context, typeSymbol);
            }
        }
        context.Emitter.Writer.Append(" ");

        for (var i = 0; i < variables.Count; i++)
        {
            var v = variables[i];
            if (isPointer)
            {
                context.Emitter.Writer.Append('*');
            }

            CppNameResolver.AppendDeclaredName(v, v.Identifier, ref context);

            WriteDeclaratorInitializer(v, ref context);

            if (i < variables.Count - 1)
            {
                context.Emitter.Writer.Append(',');
            }
        }
    }

    public static void WriteDeclaratorInitializer(VariableDeclaratorSyntax variable, ref TranspileContext context)
    {
        // An explicit initializer (= default and new() included) is a C# initialization that [SkipLocalsInit] does not
        // remove (Roslyn emits initobj for it); the attribute only affects the zero fill of a stackalloc
        if (variable.Initializer == null)
        {
            return;
        }

        context.Emitter.Writer.Append(" = ");
        if (!PinsArrayOrSpan(variable, context.Query.SemanticModel))
        {
            context.Visitor.Visit(variable.Initializer.Value);
            return;
        }

        // __curius_pinned_data(<initializer>)
        context.Emitter.Writer.Append(CuriusInternalNames.Prelude.PinnedData);
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(variable.Initializer.Value);
        }
    }

    // fixed (T* p = e) over an array or a span, whose pointer is null when e has no elements (#2902). The other forms
    // of fixed take the address of a variable (&a[i]), a string (FixedString) or GetPinnableReference
    // (PinnableReferenceMethod). An initializer whose type cannot be found is pinned too: an array then gets the null
    // pointer C# defines, a pointer passes through, and any other type fails to compile instead of running
    private static bool PinsArrayOrSpan(VariableDeclaratorSyntax variable, SemanticModel model) =>
        variable is { Parent.Parent: FixedStatementSyntax, Initializer.Value: { } initializer } &&
        (model.GetTypeSymbol(initializer) is not { } type || type is IArrayTypeSymbol || type.IsSpanOrReadOnlySpan());
}
