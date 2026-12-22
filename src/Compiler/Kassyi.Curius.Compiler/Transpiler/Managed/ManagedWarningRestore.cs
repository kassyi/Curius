using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Kassyi.Curius.Compiler.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// A plan describing the warning and nullable directives to restore after an emitted managed method.
/// </summary>
internal readonly record struct ManagedWarningRestorePlan(
    bool HasDisableAll,
    EquatableArray<string> WarningCodes,
    bool HasNullableDirective)
{
    public bool IsEmpty => !HasDisableAll && WarningCodes.IsDefaultOrEmpty && !HasNullableDirective;
}

/// <summary>
/// Emits restore directives for any warnings disabled or nullable directives declared in a method body,
/// ensuring that suppressions do not leak across generated members in the same file.
/// </summary>
internal static class ManagedWarningRestore
{
    /// <summary>
    /// Creates a restore plan by scanning descendant directive trivia within the original method declaration.
    /// </summary>
    internal static ManagedWarningRestorePlan Create(MethodDeclarationSyntax declaration) =>
        CreateOfBody((SyntaxNode?)declaration?.Body ?? declaration?.ExpressionBody);

    /// <summary>The restore plan of the accessors of <paramref name="declaration"/>.</summary>
    internal static ManagedWarningRestorePlan Create(PropertyDeclarationSyntax declaration) =>
        CreateOfBody((SyntaxNode?)declaration.AccessorList ?? declaration.ExpressionBody);

    private static ManagedWarningRestorePlan CreateOfBody(SyntaxNode? bodyNode)
    {
        if (bodyNode is null)
        {
            return default;
        }

        var hasDisableAll = false;
        var hasNullableDirective = false;
        ImmutableArray<string>.Builder? warningCodes = null;
        HashSet<string>? seenCodes = null;

        foreach (var trivia in bodyNode.DescendantTrivia(descendIntoTrivia: true))
        {
            if (!trivia.IsDirective)
            {
                continue;
            }

            var structure = trivia.GetStructure();
            if (structure is PragmaWarningDirectiveTriviaSyntax pragma)
            {
                if (pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
                {
                    if (pragma.ErrorCodes.Count == 0)
                    {
                        hasDisableAll = true;
                    }
                    else
                    {
                        foreach (var errorCode in pragma.ErrorCodes)
                        {
                            var code = GetCode(errorCode);
                            if (code.Length > 0)
                            {
                                warningCodes ??= ImmutableArray.CreateBuilder<string>();
                                seenCodes ??= new HashSet<string>(StringComparer.Ordinal);
                                if (seenCodes.Add(code))
                                {
                                    warningCodes.Add(code);
                                }
                            }
                        }
                    }
                }
            }
            else if (structure is NullableDirectiveTriviaSyntax)
            {
                hasNullableDirective = true;
            }
        }

        var codes = warningCodes is { Count: > 0 }
            ? warningCodes.ToImmutable().AsEquatableArray()
            : default;

        return new ManagedWarningRestorePlan(hasDisableAll, codes, hasNullableDirective);
    }

    // CS0162 is a name and 162 a number; the token has no trivia, which the text of the node has
    private static string GetCode(ExpressionSyntax errorCode) =>
        errorCode switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            LiteralExpressionSyntax literal => literal.Token.Text,
            _ => errorCode.GetFirstToken().Text
        };

    // #pragma warning restore <id1>, <id2>
    // #pragma warning restore
    // #nullable restore
    /// <summary>
    /// Appends warning and nullable restore directives according to the specified plan.
    /// </summary>
    internal static void Append(SourceWriter writer, in ManagedWarningRestorePlan plan)
    {
        if (plan.IsEmpty)
        {
            return;
        }

        // Ensure we start at column 0 on a new line
        writer.AppendLine();

        if (!plan.WarningCodes.IsDefaultOrEmpty)
        {
            writer.Append("#pragma warning restore ");
            for (var i = 0; i < plan.WarningCodes.Length; i++)
            {
                if (i > 0)
                {
                    writer.Append(", ");
                }
                writer.Append(plan.WarningCodes[i]);
            }
            writer.AppendLine();
        }

        if (plan.HasDisableAll)
        {
            writer.AppendLine("#pragma warning restore");
        }

        if (plan.HasNullableDirective)
        {
            writer.AppendLine("#nullable restore");
        }
    }
}
