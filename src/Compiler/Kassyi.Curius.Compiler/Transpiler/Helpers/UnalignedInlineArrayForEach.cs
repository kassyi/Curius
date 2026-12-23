namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes <c>foreach (var x in p[i].Arr)</c> over an <c>[InlineArray]</c> that lies in a field at an offset its
/// alignment does not divide (<see cref="UnalignedValueRead"/>): the loop reads each element from its address when the
/// iteration comes to it, as C# does (the loop runs over a span of the variable, so a write in the body is seen by
/// the next element), and no range-based loop takes the elements through a <c>T*</c> that C++ takes to be aligned.
/// </summary>
internal static class UnalignedInlineArrayForEach
{
    /// <summary>
    /// Writes the loop when the collection of <paramref name="node"/> is such an inline array and the loop variable
    /// takes each element by value; otherwise nothing is written and <see langword="false"/> is returned.
    /// </summary>
    /// <remarks>
    /// [WHY] The holder must be a variable (or <c>this</c>): the loop keeps its address across the iterations, which
    /// the temporary of an expression does not outlive.
    /// </remarks>
    public static bool TryTranspile(ForEachStatementSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (model.GetTypeSymbol(node.Expression) is not { } collectionType ||
            collectionType.GetAttribute(KnownAttributes.InlineArray) is not
                { ConstructorArguments: [{ Value: int length }, ..] } ||
            GetElementType(collectionType) is not { } elementType ||
            !UnalignedMemberPath.TryFind(node.Expression, model, context.Emitter.Dialect,
                context.Emitter.UnalignedReferences, out var path) ||
            path.Base is { } holder && !model.GetSafeOperation(holder).IsVariable())
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        var prefix = CuriusInternalNames.Lowering.ForEachElementPrefix;
        var addressName = $"{prefix}{context.Emitter.ForEachElementCounter++}";
        var indexName = $"{prefix}{context.Emitter.ForEachElementCounter++}";
        using (writer.Scope())
        {
            writer.Append($"const char* {addressName} = static_cast<const char*>(");
            UnalignedValueReadEmitter.AppendAddress(ref context, in path);
            writer.AppendLine(");");
            writer.Append($"for (int {indexName} = 0; {indexName} < {length}; ++{indexName})");
            writer.AppendLine();
            using (writer.Scope())
            {
                if (node.Type.IsVar)
                {
                    writer.Append("auto ");
                }
                else
                {
                    context.Emitter.Dialect.AppendType(ref context, model.GetTypeSymbol(node.Type));
                    writer.Append(' ');
                }

                CppNameResolver.AppendDeclaredName(node, node.Identifier, ref context);
                writer.Append($" = {CuriusInternalNames.Prelude.UnalignedCopy}<");
                context.Emitter.Dialect.AppendType(ref context, elementType);
                writer.Append($">({addressName} + {indexName} * sizeof(");
                context.Emitter.Dialect.AppendType(ref context, elementType);
                writer.AppendLine("));");
                LoopBodyWriter.WriteInOpenScope(
                    node, node.Statement, visitBlockDirectlyWhenUnlabeled: true, ref context);
            }
        }

        return true;
    }

    // The one instance field of an inline array struct is its element
    private static ITypeSymbol? GetElementType(ITypeSymbol collectionType)
    {
        foreach (var member in collectionType.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field)
            {
                return field.Type;
            }
        }

        return null;
    }
}
