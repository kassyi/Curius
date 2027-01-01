namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes the initialization copy of a device function (<see cref="ManagedVersionAnalysis.HasInitializationCopy"/>): the
/// copy, in the holder of its type (<see cref="ManagedHolder"/>), that exists only to keep a GPU thread from starting the
/// initialization of the type.
/// </summary>
/// <remarks>
/// [WHY] The function runs without the copy, so the copy must compile wherever the function does. C# reports every warning
/// of the body, and every use of an <c>[Experimental]</c> member, in the user's file, under the directives and the
/// configuration of that file. The copy would only repeat them, without the configuration, so all of them are disabled
/// around it and it keeps no directive of the user. A use of an <c>[Obsolete(error: true)]</c> member is an error that no
/// directive disables; C# accepts it in an <c>[Obsolete]</c> method, so the copy is one when the user's method is.
/// </remarks>
internal static class ManagedInitializationCopy
{
    // #pragma warning disable
    // <accessibility> static partial class <holder> { [EditorBrowsable] [Obsolete(...)] <copy> <stubs> }
    // #pragma warning restore
    // #pragma warning disable CS0162, CS0164, ...
    /// <summary>Writes <paramref name="copy"/>, the copy of <paramref name="method"/>, with its stubs.</summary>
    public static void Write(SourceWriter writer, MethodDeclarationSyntax copy, IMethodSymbol method,
        ManagedAccessorSet accessors)
    {
        writer.AppendLine("#pragma warning disable");
        using (writer.Scope(ManagedHolder.GetDeclaration(method), "}"))
        {
            writer.AppendLine(ManagedStateMachineEmitter.EditorBrowsableNever);
            WriteObsolete(writer, method);
            writer.AppendLine(ManagedStateMachineEmitter.ToSource(ManagedCopiedTrivia.RemoveDirectives(copy)));
            accessors.WriteTo(writer);
        }

        // The restore without codes also restores the warnings of the file header
        ManagedWarningRestore.Append(writer, new ManagedWarningRestorePlan(
            HasDisableAll: true, WarningCodes: default, HasNullableDirective: false));
    }

    // [global::System.Obsolete("<message>", DiagnosticId = "<id>")], when the method has one. Never as an error: the
    // generated callers of the copy, which the user does not write, cannot be made obsolete
    private static void WriteObsolete(SourceWriter writer, IMethodSymbol method)
    {
        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass is not { Name: "ObsoleteAttribute" } type ||
                !type.ContainingNamespace.IsSystemNamespace())
            {
                continue;
            }

            writer.Append("[global::System.Obsolete");
            using (writer.Parentheses())
            {
                // new ObsoleteAttribute() | (string message) | (string message, bool error)
                var hasMessage = attribute.ConstructorArguments is [{ Value: string }, ..];
                if (hasMessage)
                {
                    writer.Append(Literal(attribute.ConstructorArguments[0]));
                }

                foreach (var argument in attribute.NamedArguments)
                {
                    if (argument is { Key: "DiagnosticId", Value.Value: string })
                    {
                        writer.AppendIf(hasMessage, ", ");
                        writer.Append($"DiagnosticId = {Literal(argument.Value)}");
                    }
                }
            }

            writer.AppendLine("]");
            return;
        }
    }

    private static string Literal(TypedConstant value) =>
        SymbolDisplay.FormatLiteral(value.Value as string ?? string.Empty, quote: true);
}
